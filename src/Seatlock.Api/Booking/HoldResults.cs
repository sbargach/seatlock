namespace Seatlock.Api.Booking;

/// <summary>Every way creating a hold can end. The endpoint turns each one into a status code and a message.</summary>
public abstract record CreateHoldResult
{
    private CreateHoldResult() { }

    public sealed record Created(Guid HoldId, IReadOnlyList<string> Seats, DateTimeOffset ExpiresAt) : CreateHoldResult;

    /// <summary>The seat list itself is wrong: empty, too long, a bad label or a duplicate.</summary>
    public sealed record InvalidSeats(string Error) : CreateHoldResult;

    /// <summary>The labels are fine, but this showtime's auditorium has no such seats.</summary>
    public sealed record UnknownSeats(IReadOnlyList<string> Seats) : CreateHoldResult;

    public sealed record ShowtimeNotFound : CreateHoldResult;

    /// <summary>These seats were already held or sold when we looked.</summary>
    public sealed record SeatsTaken(IReadOnlyList<string> Seats) : CreateHoldResult;

    /// <summary>The seats were free when we looked, but someone changed one of them before we saved.</summary>
    public sealed record LostRace : CreateHoldResult;
}

/// <summary>Every way confirming a hold can end.</summary>
public abstract record ConfirmHoldResult
{
    private ConfirmHoldResult() { }

    public sealed record Confirmed(IReadOnlyList<string> Seats) : ConfirmHoldResult;

    public sealed record NotFound : ConfirmHoldResult;

    public sealed record Expired : ConfirmHoldResult;

    public sealed record SeatsChanged : ConfirmHoldResult;
}
