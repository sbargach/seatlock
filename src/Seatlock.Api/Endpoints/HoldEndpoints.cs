using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Seatlock.Api.Booking;
using Seatlock.Api.Data;

namespace Seatlock.Api.Endpoints;

public record CreateHoldRequest(IReadOnlyList<string>? Seats);

public record HoldResponse(Guid HoldId, IReadOnlyList<string> Seats, DateTimeOffset ExpiresAt);

public record ConfirmedHoldResponse(Guid HoldId, IReadOnlyList<string> Seats);

public static class HoldEndpoints
{
    public const int MaxSeatsPerHold = 10;

    public static IEndpointRouteBuilder MapHoldEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/showtimes/{showtimeId:int}/holds", CreateHold).WithTags("Holds");

        var holds = app.MapGroup("/holds").WithTags("Holds");
        holds.MapPost("/{holdId:guid}/confirm", Confirm);
        holds.MapDelete("/{holdId:guid}", Release);

        return app;
    }

    private static async Task<Results<Created<HoldResponse>, ValidationProblem, ProblemHttpResult>> CreateHold(
        int showtimeId,
        CreateHoldRequest request,
        SeatlockDbContext db,
        TimeProvider clock,
        IOptions<SeatlockOptions> options,
        CancellationToken ct)
    {
        if (!SeatLabel.TryParseAll(request.Seats, MaxSeatsPerHold, out var labels, out var error))
        {
            return SeatsInvalid(error);
        }

        if (!await db.Showtimes.AnyAsync(s => s.Id == showtimeId, ct))
        {
            return Problems.ShowtimeNotFound(showtimeId);
        }

        // Narrow it down in SQL by row and number, then match the exact labels here.
        var rows = labels.Select(l => l.Row).Distinct().ToList();
        var numbers = labels.Select(l => l.Number).Distinct().ToList();
        var candidates = await db.ShowtimeSeats
            .Include(s => s.Seat)
            .Where(s => s.ShowtimeId == showtimeId && rows.Contains(s.Seat.Row) && numbers.Contains(s.Seat.Number))
            .ToListAsync(ct);

        var seats = candidates
            .Where(s => labels.Contains(new SeatLabel(s.Seat.Row, s.Seat.Number)))
            .OrderBy(s => s.Id)
            .ToList();

        if (seats.Count != labels.Count)
        {
            var unknown = labels.Where(l => !seats.Any(s => s.Seat.Row == l.Row && s.Seat.Number == l.Number));
            return SeatsInvalid($"This showtime has no seat {string.Join(", ", unknown)}.");
        }

        var now = clock.GetUtcNow();
        var taken = seats.Where(s => !s.IsAvailableAt(now)).Select(s => s.Seat.Label).ToList();
        if (taken.Count > 0)
        {
            return Problems.SeatsTaken($"Already taken: {string.Join(", ", taken)}.");
        }

        var holdId = Guid.NewGuid();
        var expiresAt = now + options.Value.HoldDuration;
        foreach (var seat in seats)
        {
            seat.Hold(holdId, expiresAt);
        }

        try
        {
            // One SaveChanges, one transaction. Every UPDATE checks the rowversion we read above,
            // so if anyone changed one of these seats in the meantime, nothing is saved.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.SeatsTaken("Someone else just took one or more of these seats.");
        }

        var held = seats.Select(s => s.Seat.Label).ToList();
        return TypedResults.Created((string?)null, new HoldResponse(holdId, held, expiresAt));
    }

    private static async Task<Results<Ok<ConfirmedHoldResponse>, ProblemHttpResult>> Confirm(
        Guid holdId, SeatlockDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var seats = await db.ShowtimeSeats
            .Include(s => s.Seat)
            .Where(s => s.HoldId == holdId)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

        if (seats.Count == 0)
        {
            return Problems.HoldNotFound(holdId);
        }

        var response = new ConfirmedHoldResponse(holdId, seats.Select(s => s.Seat.Label).ToList());

        // Confirming twice (e.g. a retry after a timeout) is fine and gives the same answer.
        if (seats.All(s => s.Status == SeatStatus.Sold))
        {
            return TypedResults.Ok(response);
        }

        var now = clock.GetUtcNow();
        if (seats.Any(s => s.StatusAt(now) != SeatStatus.Held))
        {
            return Problems.HoldExpired(holdId);
        }

        foreach (var seat in seats)
        {
            seat.Sell();
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.SeatsTaken("The seats changed while confirming. Check your hold and try again.");
        }

        return TypedResults.Ok(response);
    }

    private static async Task<NoContent> Release(Guid holdId, SeatlockDbContext db, CancellationToken ct)
    {
        // A single UPDATE statement, so there is nothing to race against. Sold seats are left alone.
        await db.ShowtimeSeats
            .Where(s => s.HoldId == holdId && s.Status == SeatStatus.Held)
            .ExecuteUpdateAsync(update => update
                .SetProperty(s => s.Status, SeatStatus.Available)
                .SetProperty(s => s.HoldId, (Guid?)null)
                .SetProperty(s => s.HeldUntil, (DateTimeOffset?)null), ct);

        return TypedResults.NoContent();
    }

    private static ValidationProblem SeatsInvalid(string error) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["seats"] = [error] });
}
