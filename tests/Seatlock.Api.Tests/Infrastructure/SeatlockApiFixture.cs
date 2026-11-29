using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Data;
using Testcontainers.MsSql;

namespace Seatlock.Api.Tests.Infrastructure;

/// <summary>
/// One SQL Server container and one app for all database tests. Tests don't clean up;
/// each one creates its own auditorium and showtime, so they never see each other's seats.
/// </summary>
public sealed class SeatlockApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private string _connectionString = "";

    /// <summary>The app's clock. Tests move it forward to make holds expire.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public async Task InitializeAsync()
    {
        await _sql.StartAsync();

        _connectionString = new SqlConnectionStringBuilder(_sql.GetConnectionString())
        {
            InitialCatalog = "seatlock_tests",
        }.ConnectionString;

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _sql.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Seatlock", _connectionString);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
    }

    public string ConnectionString => _connectionString;

    public SeatlockDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SeatlockDbContext>().UseSqlServer(_connectionString).Options);

    /// <summary>A fresh showtime in its own auditorium with rows E-G, 12 seats each.</summary>
    public async Task<int> CreateShowtimeAsync()
    {
        await using var db = CreateDbContext();
        var auditorium = Auditorium.WithSeats($"Test {Guid.NewGuid():N}", rows: "EFG", seatsPerRow: 12);
        var showtime = Showtime.Schedule(auditorium, "Test Movie", Clock.GetUtcNow().AddDays(1));
        db.Showtimes.Add(showtime);
        await db.SaveChangesAsync();
        return showtime.Id;
    }

    /// <summary>The raw rows in the database, without the expiry rule applied.</summary>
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
