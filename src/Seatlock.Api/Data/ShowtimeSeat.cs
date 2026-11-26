namespace Seatlock.Api.Data;

public enum SeatStatus
{
    Available,
    Held,
    Sold,
}

/// <summary>
/// The state of one seat for one showtime. This row is what concurrent requests fight over:
/// every update checks <see cref="Version"/>, so only one of them can win.
/// </summary>
public class ShowtimeSeat
{
    public int Id { get; set; }
    public int ShowtimeId { get; set; }
    public int SeatId { get; set; }
    public Seat Seat { get; set; } = null!;
    public SeatStatus Status { get; set; } = SeatStatus.Available;
    public Guid? HoldId { get; set; }
    public DateTimeOffset? HeldUntil { get; set; }

    /// <summary>SQL Server rowversion, changes on every update of the row.</summary>
    public byte[] Version { get; set; } = null!;

    /// <summary>A hold that has run out counts as available, even if nobody cleaned it up yet.</summary>
    public static SeatStatus EffectiveStatus(SeatStatus status, DateTimeOffset? heldUntil, DateTimeOffset now) =>
        status == SeatStatus.Held && heldUntil <= now ? SeatStatus.Available : status;

    public SeatStatus StatusAt(DateTimeOffset now) => EffectiveStatus(Status, HeldUntil, now);

    public bool IsAvailableAt(DateTimeOffset now) => StatusAt(now) == SeatStatus.Available;

    public void Hold(Guid holdId, DateTimeOffset until)
    {
        Status = SeatStatus.Held;
        HoldId = holdId;
        HeldUntil = until;
    }

    public void Sell()
    {
        // HoldId stays, so confirming the same hold again can be answered with 200.
        Status = SeatStatus.Sold;
        HeldUntil = null;
    }
}
