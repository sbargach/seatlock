using System.Diagnostics;
using System.Net;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Booking;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

[Collection(DatabaseCollection.Name)]
public class HoldExpiryTests(SeatlockApiFixture api)
{
    // Service Bus decides when to deliver, so this one runs on the real clock.
    [Fact]
    public async Task Seats_are_released_by_the_queue_when_nobody_confirms()
    {
        await using var app = AppWithConsumer();
        var client = app.CreateClient();
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7", "F8"));

        await WaitUntilAsync(async () =>
            (await api.GetSeatRowsAsync(showtimeId)).All(s => s.Status == SeatStatus.Available));

        var confirm = await client.PostAsync($"/holds/{hold.HoldId}/confirm", null);
        Assert.Equal(HttpStatusCode.Gone, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await HoldAsync(client, showtimeId, "F7", "F8")).StatusCode);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Unreadable_messages_go_straight_to_the_dead_letter_queue(string body)
    {
        await using var app = AppWithConsumer();
        var serviceBus = app.Services.GetRequiredService<ServiceBusClient>();
        await using var deadLetters = serviceBus.CreateReceiver(HoldExpiryQueue.Name, new ServiceBusReceiverOptions
        {
            SubQueue = SubQueue.DeadLetter,
            ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete,
        });
        var message = new ServiceBusMessage(body) { MessageId = Guid.NewGuid().ToString() };

        await app.Services.GetRequiredService<ServiceBusSender>().SendMessageAsync(message);

        var deadLetter = await deadLetters.ReceiveMessageAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(deadLetter);
        Assert.Equal(message.MessageId, deadLetter.MessageId);
        Assert.Equal(HoldExpiryConsumer.UnreadableReason, deadLetter.DeadLetterReason);
    }

    [Fact]
    public async Task Expiry_only_touches_holds_that_ran_out()
    {
        var clock = new FakeTimeProvider(api.Now);
        await using var app = AppWithClock(clock);
        var client = app.CreateClient();
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7", "F8"));

        Assert.Equal(0, await ExpireAsync(app, hold.HoldId));

        clock.Advance(TimeSpan.FromMinutes(8));
        Assert.Equal(2, await ExpireAsync(app, hold.HoldId));
        Assert.Equal(0, await ExpireAsync(app, hold.HoldId));
    }

    [Fact]
    public async Task Expiry_leaves_sold_seats_and_newer_holds_alone()
    {
        var clock = new FakeTimeProvider(api.Now);
        await using var app = AppWithClock(clock);
        var client = app.CreateClient();
        var showtimeId = await api.CreateShowtimeAsync();
        var sold = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "E1"));
        await client.PostAsync($"/holds/{sold.HoldId}/confirm", null);
        var abandoned = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7"));

        clock.Advance(TimeSpan.FromMinutes(9));
        var newer = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7"));

        Assert.Equal(0, await ExpireAsync(app, sold.HoldId));
        Assert.Equal(0, await ExpireAsync(app, abandoned.HoldId));

        var rows = await api.GetSeatRowsAsync(showtimeId);
        Assert.Equal(SeatStatus.Sold, rows.Single(s => s.Seat.Label == "E1").Status);
        Assert.Equal(newer.HoldId, rows.Single(s => s.Seat.Label == "F7").HoldId);
    }

    [Fact]
    public async Task Holding_still_works_when_service_bus_is_down()
    {
        await using var app = api.WithWebHostBuilder(b => b.UseSetting(
            "ServiceBus:ConnectionString",
            "Endpoint=sb://127.0.0.1:1;SharedAccessKeyName=x;SharedAccessKey=x;UseDevelopmentEmulator=true"));
        var client = app.CreateClient();
        var showtimeId = await api.CreateShowtimeAsync();
        var stopwatch = Stopwatch.StartNew();

        var response = await HoldAsync(client, showtimeId, "F7");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    private WebApplicationFactory<Program> AppWithConsumer() =>
        api.WithWebHostBuilder(b => b
            .UseSetting("Seatlock:HoldDuration", "00:00:02")
            .ConfigureTestServices(services => services
                .AddSingleton(TimeProvider.System)
                .AddHostedService<HoldExpiryConsumer>()));

    private WebApplicationFactory<Program> AppWithClock(TimeProvider clock) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddSingleton(clock)));

    private static async Task<int> ExpireAsync(WebApplicationFactory<Program> app, Guid holdId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<HoldService>().ExpireAsync(holdId, default);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!await condition())
        {
            await Task.Delay(200, timeout.Token);
        }
    }
}
