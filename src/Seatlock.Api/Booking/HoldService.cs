using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Seatlock.Api.Data;

namespace Seatlock.Api.Booking;

public class HoldService(
    SeatlockDbContext db, TimeProvider clock, IOptions<SeatlockOptions> options, HoldExpiryQueue expiryQueue)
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
        var taken = seats.Where(s => s.StatusAt(now) != SeatStatus.Available).Select(s => s.Seat.Label).ToList();
        if (taken.Count > 0)
        {
            return new CreateHoldResult.SeatsTaken(taken);
        }

        var holdId = Guid.NewGuid();
        var duration = options.Value.HoldDuration;
        foreach (var seat in seats)
        {
            seat.Hold(holdId, now, duration);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new CreateHoldResult.LostRace();
        }

        var expiresAt = now + duration;
        await expiryQueue.ScheduleAsync(holdId, expiresAt);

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
            seat.Sell(now);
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

    public Task ReleaseAsync(Guid holdId, CancellationToken ct) =>
        db.ShowtimeSeats
            .Where(s => s.HoldId == holdId && s.Status == SeatStatus.Held)
            .ExecuteUpdateAsync(update => update
                .SetProperty(s => s.Status, SeatStatus.Available)
                .SetProperty(s => s.HoldId, (Guid?)null)
                .SetProperty(s => s.HeldUntil, (DateTimeOffset?)null), ct);

    public Task<int> ExpireAsync(Guid holdId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // HoldId stays, so confirming too late still gets "expired" and not "not found".
        return db.ShowtimeSeats
            .Where(s => s.HoldId == holdId && s.Status == SeatStatus.Held && s.HeldUntil <= now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(s => s.Status, SeatStatus.Available)
                .SetProperty(s => s.HeldUntil, (DateTimeOffset?)null), ct);
    }

    private async Task<List<ShowtimeSeat>> FindSeatsAsync(int showtimeId, List<SeatLabel> labels, CancellationToken ct)
    {
        // Rows x numbers matches too much (F7 and G8 also finds F8), the exact match happens below.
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
