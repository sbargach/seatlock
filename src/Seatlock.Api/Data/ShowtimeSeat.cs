using System.Linq.Expressions;

namespace Seatlock.Api.Data;

public enum SeatStatus
{
    Available,
    Held,
    Sold,
}

public class ShowtimeSeat
{
    public int Id { get; private set; }
    public int ShowtimeId { get; private set; }
    public int SeatId { get; private set; }
    public required Seat Seat { get; init; }
    public SeatStatus Status { get; private set; } = SeatStatus.Available;
    public Guid? HoldId { get; private set; }
    public DateTimeOffset? HeldUntil { get; private set; }
    public byte[] Version { get; private set; } = null!;

    // Same rule as StatusAt, in a form EF can translate to SQL.
    public static Expression<Func<ShowtimeSeat, bool>> AvailableAt(DateTimeOffset now) =>
        s => s.Status == SeatStatus.Available || (s.Status == SeatStatus.Held && s.HeldUntil <= now);

    public SeatStatus StatusAt(DateTimeOffset now) =>
        Status == SeatStatus.Held && HeldUntil <= now ? SeatStatus.Available : Status;

    public void Hold(Guid holdId, DateTimeOffset now, TimeSpan duration)
    {
        if (StatusAt(now) != SeatStatus.Available)
        {
            throw new InvalidOperationException($"Showtime seat {Id} is {Status} and can't be held.");
        }

        Status = SeatStatus.Held;
        HoldId = holdId;
        HeldUntil = now + duration;
    }

    public void Sell(DateTimeOffset now)
    {
        if (StatusAt(now) != SeatStatus.Held)
        {
            throw new InvalidOperationException($"Showtime seat {Id} isn't held and can't be sold.");
        }

        // HoldId stays, so confirming the same hold again can be answered with 200.
        Status = SeatStatus.Sold;
        HeldUntil = null;
    }
}
