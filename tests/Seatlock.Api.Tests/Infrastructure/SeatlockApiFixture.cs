using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Networks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Booking;
using Seatlock.Api.Data;
using Testcontainers.MsSql;
using Testcontainers.ServiceBus;

namespace Seatlock.Api.Tests.Infrastructure;

// Tests don't clean up. Each one creates its own showtime, so they never see each other's seats.
public sealed class SeatlockApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private const string SqlAlias = "sql";

    private readonly INetwork _network = new NetworkBuilder().Build();
    private readonly MsSqlContainer _sql;
    private readonly ServiceBusContainer _serviceBus;

    public SeatlockApiFixture()
    {
        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithNetwork(_network)
            .WithNetworkAliases(SqlAlias)
            .Build();
        _serviceBus = new ServiceBusBuilder("mcr.microsoft.com/azure-messaging/servicebus-emulator:latest")
            .WithAcceptLicenseAgreement(true)
            .WithMsSqlContainer(_network, _sql, SqlAlias)
            .WithConfig("servicebus.json")
            .Build();
    }

    public DateTimeOffset Now { get; } = DateTimeOffset.UtcNow;

    public string ConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        await _serviceBus.StartAsync();

        ConnectionString = new SqlConnectionStringBuilder(_sql.GetConnectionString())
        {
            InitialCatalog = "seatlock_tests",
        }.ConnectionString;

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _serviceBus.DisposeAsync();
        await _sql.DisposeAsync();
        await _network.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Seatlock", ConnectionString);
        builder.UseSetting("ServiceBus:ConnectionString", _serviceBus.GetConnectionString());
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now));

            // All test apps share one queue. A consumer with a stopped clock would eat messages meant for another app.
            services.Remove(services.Single(s => s.ImplementationType == typeof(HoldExpiryConsumer)));
        });
    }

    public HttpClient CreateClient(TimeProvider clock) =>
        WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddSingleton(clock))).CreateClient();

    public SeatlockDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SeatlockDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task<int> CreateShowtimeAsync()
    {
        await using var db = CreateDbContext();
        var auditorium = Auditorium.WithSeats($"Test {Guid.NewGuid():N}", rows: "EFG", seatsPerRow: 12);
        var showtime = Showtime.Schedule(auditorium, "Test Movie", Now.AddDays(1));
        db.Showtimes.Add(showtime);
        await db.SaveChangesAsync();
        return showtime.Id;
    }

    public async Task<List<ShowtimeSeat>> GetSeatRowsAsync(int showtimeId)
    {
        await using var db = CreateDbContext();
        return await db.ShowtimeSeats.AsNoTracking().Include(s => s.Seat)
            .Where(s => s.ShowtimeId == showtimeId)
            .ToListAsync();
    }

    public static Task<HttpResponseMessage> HoldAsync(HttpClient client, int showtimeId, params string[] seats) =>
        client.PostAsJsonAsync($"/showtimes/{showtimeId}/holds", new { seats });

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json))!;
}

[CollectionDefinition(Name)]
public class DatabaseCollection : ICollectionFixture<SeatlockApiFixture>
{
    public const string Name = "Database";
}
