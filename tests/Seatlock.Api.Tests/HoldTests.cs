using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

[Collection(DatabaseCollection.Name)]
public class HoldTests(SeatlockApiFixture api)
{
    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Hold_returns_201_and_seats_show_as_held()
    {
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await HoldAsync(_client, showtimeId, "F7", "f8");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var hold = await ReadAsync<HoldResponse>(response);
        Assert.Equal(["F7", "F8"], hold.Seats);
        Assert.Equal(api.Now.AddMinutes(8), hold.ExpiresAt);

        var seatMap = await ReadAsync<SeatMapResponse>(await _client.GetAsync($"/showtimes/{showtimeId}/seats"));
        var held = seatMap.Seats.Where(s => s.Status == SeatStatus.Held).Select(s => s.Seat);
        Assert.Equal(["F7", "F8"], held);
    }

    [Fact]
    public async Task Second_hold_on_the_same_seat_is_409()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        await HoldAsync(_client, showtimeId, "F7");

        var response = await HoldAsync(_client, showtimeId, "F6", "F7");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadAsync<ProblemDetails>(response);
        Assert.Contains("F7", problem.Detail);

        // All or nothing: F6 was free but must not have been held.
        var f6 = (await api.GetSeatRowsAsync(showtimeId)).Single(s => s.Seat.Label == "F6");
        Assert.Equal(SeatStatus.Available, f6.Status);
    }

    [Fact]
    public async Task Expired_hold_frees_the_seat_and_can_no_longer_be_confirmed()
    {
        var clock = new FakeTimeProvider(api.Now);
        var client = api.CreateClient(clock);
        var showtimeId = await api.CreateShowtimeAsync();
        var first = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7"));

        clock.Advance(TimeSpan.FromMinutes(9));

        var seatMap = await ReadAsync<SeatMapResponse>(await client.GetAsync($"/showtimes/{showtimeId}/seats"));
        Assert.Equal(SeatStatus.Available, seatMap.Seats.Single(s => s.Seat == "F7").Status);
        var showtimes = await ReadAsync<List<ShowtimeResponse>>(await client.GetAsync("/showtimes"));
        Assert.Equal(36, showtimes.Single(s => s.Id == showtimeId).AvailableSeats);
        Assert.Equal(HttpStatusCode.Gone, (await client.PostAsync($"/holds/{first.HoldId}/confirm", null)).StatusCode);

        var second = await HoldAsync(client, showtimeId, "F7");
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        // The seat now belongs to the second hold, so the first one is simply gone.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/holds/{first.HoldId}/confirm", null)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("F7,F7")]
    [InlineData("F7,f7")]
    [InlineData("7F")]
    [InlineData(" ")]
    [InlineData("Z1")]
    [InlineData("F13")]
    [InlineData("E1,E2,E3,E4,E5,E6,E7,E8,E9,E10,E11")]
    public async Task Invalid_seat_lists_are_400(string seatList)
    {
        var showtimeId = await api.CreateShowtimeAsync();
        string[] seats = seatList.Length == 0 ? [] : seatList.Split(',');

        var response = await HoldAsync(_client, showtimeId, seats);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ValidationProblemDetails>(response);
        Assert.True(problem.Errors.ContainsKey("seats"));
    }

    [Fact]
    public async Task Missing_seats_property_is_400()
    {
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await _client.PostAsJsonAsync($"/showtimes/{showtimeId}/holds", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Hold_for_unknown_showtime_is_404()
    {
        var response = await HoldAsync(_client, 999999, "F7");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
