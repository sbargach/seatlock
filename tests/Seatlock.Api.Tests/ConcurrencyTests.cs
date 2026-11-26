using System.Net;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

[Collection(DatabaseCollection.Name)]
public class ConcurrencyTests(SeatlockApiFixture api)
{
    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Fifty_people_clicking_the_same_seat_gives_exactly_one_hold()
    {
        var showtimeId = await api.CreateShowtimeAsync();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 50).Select(_ => HoldAsync(_client, showtimeId, "F7")));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(49, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var winner = await ReadAsync<HoldResponse>(responses.Single(r => r.StatusCode == HttpStatusCode.Created));
        var f7 = (await api.GetSeatRowsAsync(showtimeId)).Single(s => s.Seat.Label == "F7");
        Assert.Equal(SeatStatus.Held, f7.Status);
        Assert.Equal(winner.HoldId, f7.HoldId);
    }

    [Fact]
    public async Task Overlapping_multi_seat_holds_never_share_a_seat()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        string[][] requests =
        [
            .. Enumerable.Repeat<string[]>(["F7", "F8"], 20),
            .. Enumerable.Repeat<string[]>(["F8", "F9"], 20),
            .. Enumerable.Repeat<string[]>(["F10", "F11"], 10),
        ];

        var responses = await Task.WhenAll(requests.Select(seats => HoldAsync(_client, showtimeId, seats)));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
        var winners = await Task.WhenAll(responses
            .Where(r => r.StatusCode == HttpStatusCode.Created)
            .Select(ReadAsync<HoldResponse>));

        // Everyone wanted F8 except the F10+F11 group, so one winner there and one winner for F10+F11.
        Assert.Equal(2, winners.Length);
        Assert.Single(winners, w => w.Seats.Contains("F8"));
        Assert.Single(winners, w => w.Seats.Contains("F10"));

        // The database agrees: every held seat belongs to a winner, and each winner got all of its seats.
        var held = (await api.GetSeatRowsAsync(showtimeId)).Where(s => s.Status == SeatStatus.Held).ToList();
        Assert.Equal(winners.Sum(w => w.Seats.Count), held.Count);
        foreach (var winner in winners)
        {
            var seatsOfWinner = held.Where(s => s.HoldId == winner.HoldId).Select(s => s.Seat.Label).Order();
            Assert.Equal(winner.Seats.Order(), seatsOfWinner);
        }
    }
}
