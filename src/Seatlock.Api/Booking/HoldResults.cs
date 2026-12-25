namespace Seatlock.Api.Booking;

public abstract record CreateHoldResult
{
    private CreateHoldResult() { }

    public sealed record Created(Guid HoldId, IReadOnlyList<string> Seats, DateTimeOffset ExpiresAt) : CreateHoldResult;

    public sealed record InvalidSeats(string Error) : CreateHoldResult;

    public sealed record UnknownSeats(IReadOnlyList<string> Seats) : CreateHoldResult;

    public sealed record ShowtimeNotFound : CreateHoldResult;

    public sealed record SeatsTaken(IReadOnlyList<string> Seats) : CreateHoldResult;

    public sealed record LostRace : CreateHoldResult;
}

public abstract record ConfirmHoldResult
{
    private ConfirmHoldResult() { }

    public sealed record Confirmed(IReadOnlyList<string> Seats) : ConfirmHoldResult;

    public sealed record NotFound : ConfirmHoldResult;

    public sealed record Expired : ConfirmHoldResult;

    public sealed record SeatsChanged : ConfirmHoldResult;
}
