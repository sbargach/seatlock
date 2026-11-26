using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Seatlock.Api.Data;

namespace Seatlock.Api.Endpoints;

public record ShowtimeResponse(int Id, string MovieTitle, string Auditorium, DateTimeOffset StartsAt, int AvailableSeats);

public record SeatResponse(string Seat, string Row, int Number, SeatStatus Status);

public record SeatMapResponse(int ShowtimeId, string MovieTitle, DateTimeOffset StartsAt, IReadOnlyList<SeatResponse> Seats);

public static class ShowtimeEndpoints
{
    public static IEndpointRouteBuilder MapShowtimeEndpoints(this IEndpointRouteBuilder app)
    {
        var showtimes = app.MapGroup("/showtimes").WithTags("Showtimes");

        showtimes.MapGet("/", ListUpcoming);
        showtimes.MapGet("/{showtimeId:int}/seats", GetSeatMap);

        return app;
    }

    private static async Task<Ok<List<ShowtimeResponse>>> ListUpcoming(
        SeatlockDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        var showtimes = await db.Showtimes
            .Where(s => s.StartsAt > now)
            .OrderBy(s => s.StartsAt)
            .Select(s => new ShowtimeResponse(
                s.Id,
                s.MovieTitle,
                s.Auditorium.Name,
                s.StartsAt,
                s.Seats.Count(seat => seat.Status == SeatStatus.Available
                    || (seat.Status == SeatStatus.Held && seat.HeldUntil <= now))))
            .ToListAsync(ct);

        return TypedResults.Ok(showtimes);
    }

    private static async Task<Results<Ok<SeatMapResponse>, ProblemHttpResult>> GetSeatMap(
        int showtimeId, SeatlockDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var showtime = await db.Showtimes
            .Where(s => s.Id == showtimeId)
            .Select(s => new { s.MovieTitle, s.StartsAt })
            .SingleOrDefaultAsync(ct);

        if (showtime is null)
        {
            return Problems.ShowtimeNotFound(showtimeId);
        }

        var seats = await db.ShowtimeSeats
            .Where(s => s.ShowtimeId == showtimeId)
            .OrderBy(s => s.Seat.Row).ThenBy(s => s.Seat.Number)
            .Select(s => new { s.Seat.Row, s.Seat.Number, s.Status, s.HeldUntil })
            .ToListAsync(ct);

        var now = clock.GetUtcNow();
        var seatMap = seats
            .Select(s => new SeatResponse(
                $"{s.Row}{s.Number}", s.Row, s.Number, ShowtimeSeat.EffectiveStatus(s.Status, s.HeldUntil, now)))
            .ToList();

        return TypedResults.Ok(new SeatMapResponse(showtimeId, showtime.MovieTitle, showtime.StartsAt, seatMap));
    }
}
