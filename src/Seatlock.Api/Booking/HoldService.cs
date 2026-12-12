using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Seatlock.Api.Data;

namespace Seatlock.Api.Booking;

/// <summary>
/// Holding, confirming and releasing seats. Knows the booking rules and the database,
/// not HTTP: status codes and the wording of errors are up to the endpoint.
/// </summary>
public class HoldService(SeatlockDbContext db, TimeProvider clock, IOptions<SeatlockOptions> options)
{
    public const int MaxSeatsPerHold = 10;

    public async Task<CreateHoldResult> CreateAsync(int showtimeId, IReadOnlyList<string>? requestedSeats, CancellationToken ct)
    {
        if (!SeatLabel.TryParseAll(requestedSeats, MaxSeatsPerHold, out var labels, out var error))
        {
            return new CreateHoldResult.InvalidSeats(error);
        }

        if (!await db.Showtimes.AnyAsync(s => s.Id == showtimeId, ct))
        {
            return new CreateHoldResult.ShowtimeNotFound();
        }

        var seats = await FindSeatsAsync(showtimeId, labels, ct);
        if (seats.Count != labels.Count)
        {
            var unknown = labels.Where(l => !seats.Any(s => s.Seat.Row == l.Row && s.Seat.Number == l.Number));
            return new CreateHoldResult.UnknownSeats(unknown.Select(l => l.ToString()).ToList());
        }

        var now = clock.GetUtcNow();
        var taken = seats.Where(s => !s.IsAvailableAt(now)).Select(s => s.Seat.Label).ToList();
        if (taken.Count > 0)
        {
            return new CreateHoldResult.SeatsTaken(taken);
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
            return new CreateHoldResult.LostRace();
        }

        return new CreateHoldResult.Created(holdId, Labels(seats), expiresAt);
    }

    public async Task<ConfirmHoldResult> ConfirmAsync(Guid holdId, CancellationToken ct)
    {
        var seats = await db.ShowtimeSeats
            .Include(s => s.Seat)
            .Where(s => s.HoldId == holdId)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

        if (seats.Count == 0)
        {
            return new ConfirmHoldResult.NotFound();
        }

        // Confirming twice (e.g. a retry after a timeout) is fine and gives the same answer.
        if (seats.All(s => s.Status == SeatStatus.Sold))
        {
            return new ConfirmHoldResult.Confirmed(Labels(seats));
        }

        var now = clock.GetUtcNow();
        if (seats.Any(s => s.StatusAt(now) != SeatStatus.Held))
        {
            return new ConfirmHoldResult.Expired();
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
            return new ConfirmHoldResult.SeatsChanged();
        }

        return new ConfirmHoldResult.Confirmed(Labels(seats));
    }

    /// <summary>Gives the held seats back. Sold seats are left alone, an unknown hold is not an error.</summary>
    public Task ReleaseAsync(Guid holdId, CancellationToken ct) =>
        // A single UPDATE statement, so there is nothing to race against.
        db.ShowtimeSeats
            .Where(s => s.HoldId == holdId && s.Status == SeatStatus.Held)
            .ExecuteUpdateAsync(update => update
                .SetProperty(s => s.Status, SeatStatus.Available)
                .SetProperty(s => s.HoldId, (Guid?)null)
                .SetProperty(s => s.HeldUntil, (DateTimeOffset?)null), ct);

    private async Task<List<ShowtimeSeat>> FindSeatsAsync(int showtimeId, List<SeatLabel> labels, CancellationToken ct)
    {
        // Narrow it down in SQL by row and number, then match the exact labels here.
        var rows = labels.Select(l => l.Row).Distinct().ToList();
        var numbers = labels.Select(l => l.Number).Distinct().ToList();
        var candidates = await db.ShowtimeSeats
            .Include(s => s.Seat)
            .Where(s => s.ShowtimeId == showtimeId && rows.Contains(s.Seat.Row) && numbers.Contains(s.Seat.Number))
            .ToListAsync(ct);

        return candidates
            .Where(s => labels.Contains(new SeatLabel(s.Seat.Row, s.Seat.Number)))
            .OrderBy(s => s.Id)
            .ToList();
    }

    private static List<string> Labels(IEnumerable<ShowtimeSeat> seats) => seats.Select(s => s.Seat.Label).ToList();
}
