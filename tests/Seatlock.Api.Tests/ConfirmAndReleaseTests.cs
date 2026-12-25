using System.Net;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

[Collection(DatabaseCollection.Name)]
public class ConfirmAndReleaseTests(SeatlockApiFixture api)
{
    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Confirm_sells_the_seats_and_is_safe_to_repeat()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(_client, showtimeId, "G1", "G2"));

        var first = await _client.PostAsync($"/holds/{hold.HoldId}/confirm", null);
        var second = await _client.PostAsync($"/holds/{hold.HoldId}/confirm", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(["G1", "G2"], (await ReadAsync<ConfirmedHoldResponse>(second)).Seats);

        var sold = (await api.GetSeatRowsAsync(showtimeId)).Where(s => s.Status == SeatStatus.Sold);
        Assert.Equal(["G1", "G2"], sold.Select(s => s.Seat.Label).Order());
    }

    [Fact]
    public async Task Sold_seats_cannot_be_held_even_much_later()
    {
        var clock = new FakeTimeProvider(api.Now);
        var client = api.CreateClient(clock);
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "G1"));
        await client.PostAsync($"/holds/{hold.HoldId}/confirm", null);

        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(HttpStatusCode.Conflict, (await HoldAsync(client, showtimeId, "G1")).StatusCode);
    }

    [Fact]
    public async Task Release_makes_the_seats_available_again()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(_client, showtimeId, "E5", "E6"));

        var response = await _client.DeleteAsync($"/holds/{hold.HoldId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var rows = await api.GetSeatRowsAsync(showtimeId);
        Assert.All(rows, s => Assert.Equal(SeatStatus.Available, s.Status));
        Assert.All(rows, s => Assert.Null(s.HoldId));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/holds/{hold.HoldId}/confirm", null)).StatusCode);
    }

    [Fact]
    public async Task Release_does_not_undo_a_sale()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(_client, showtimeId, "E5"));
        await _client.PostAsync($"/holds/{hold.HoldId}/confirm", null);

        await _client.DeleteAsync($"/holds/{hold.HoldId}");

        var e5 = (await api.GetSeatRowsAsync(showtimeId)).Single(s => s.Seat.Label == "E5");
        Assert.Equal(SeatStatus.Sold, e5.Status);
    }

    [Fact]
    public async Task Confirming_an_unknown_hold_is_404()
    {
        var response = await _client.PostAsync($"/holds/{Guid.NewGuid()}/confirm", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
