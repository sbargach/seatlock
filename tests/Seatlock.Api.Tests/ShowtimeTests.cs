using System.Net;
using Microsoft.Extensions.Time.Testing;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

[Collection(DatabaseCollection.Name)]
public class ShowtimeTests(SeatlockApiFixture api)
{
    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Upcoming_showtimes_include_a_new_showtime()
    {
        var showtimeId = await api.CreateShowtimeAsync();

        var showtimes = await ReadAsync<List<ShowtimeResponse>>(await _client.GetAsync("/showtimes"));

        var showtime = Assert.Single(showtimes, s => s.Id == showtimeId);
        Assert.Equal(36, showtime.AvailableSeats);
    }

    [Fact]
    public async Task Seat_map_of_a_new_showtime_is_all_available()
    {
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await _client.GetAsync($"/showtimes/{showtimeId}/seats");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var seatMap = await ReadAsync<SeatMapResponse>(response);
        Assert.Equal(36, seatMap.Seats.Count);
        Assert.All(seatMap.Seats, s => Assert.Equal(SeatStatus.Available, s.Status));
        Assert.Equal("E1", seatMap.Seats[0].Seat);
    }

    [Theory]
    [InlineData(-1, 34)]
    [InlineData(0, 36)]
    public async Task List_and_seat_map_agree_on_when_a_hold_ends(int ticksFromExpiry, int expectedAvailable)
    {
        var clock = new FakeTimeProvider(api.Now);
        var client = api.CreateClient(clock);
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(client, showtimeId, "F7", "F8"));

        clock.SetUtcNow(hold.ExpiresAt.AddTicks(ticksFromExpiry));

        var showtimes = await ReadAsync<List<ShowtimeResponse>>(await client.GetAsync("/showtimes"));
        var seatMap = await ReadAsync<SeatMapResponse>(await client.GetAsync($"/showtimes/{showtimeId}/seats"));
        Assert.Equal(expectedAvailable, showtimes.Single(s => s.Id == showtimeId).AvailableSeats);
        Assert.Equal(expectedAvailable, seatMap.Seats.Count(s => s.Status == SeatStatus.Available));
    }

    [Fact]
    public async Task Seat_map_of_unknown_showtime_is_404()
    {
        var response = await _client.GetAsync("/showtimes/999999/seats");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
