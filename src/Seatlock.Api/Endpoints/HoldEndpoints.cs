using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Seatlock.Api.Booking;

namespace Seatlock.Api.Endpoints;

public record CreateHoldRequest(IReadOnlyList<string>? Seats);

public record HoldResponse(Guid HoldId, IReadOnlyList<string> Seats, DateTimeOffset ExpiresAt);

public record ConfirmedHoldResponse(Guid HoldId, IReadOnlyList<string> Seats);

/// <summary>The HTTP side of holds: routes, request and response shapes, status codes. The rules are in <see cref="HoldService"/>.</summary>
public static class HoldEndpoints
{
    public static IEndpointRouteBuilder MapHoldEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/showtimes/{showtimeId:int}/holds", CreateHold).WithTags("Holds");

        var holds = app.MapGroup("/holds").WithTags("Holds");
        holds.MapPost("/{holdId:guid}/confirm", Confirm);
        holds.MapDelete("/{holdId:guid}", Release);

        return app;
    }

    private static async Task<Results<Created<HoldResponse>, ValidationProblem, ProblemHttpResult>> CreateHold(
        int showtimeId, CreateHoldRequest request, HoldService holds, CancellationToken ct) =>
        await holds.CreateAsync(showtimeId, request.Seats, ct) switch
        {
            CreateHoldResult.Created created => TypedResults.Created(
                (string?)null, new HoldResponse(created.HoldId, created.Seats, created.ExpiresAt)),
            CreateHoldResult.InvalidSeats invalid => SeatsInvalid(invalid.Error),
            CreateHoldResult.UnknownSeats unknown => SeatsInvalid(
                $"This showtime has no seat {string.Join(", ", unknown.Seats)}."),
            CreateHoldResult.ShowtimeNotFound => Problems.ShowtimeNotFound(showtimeId),
            CreateHoldResult.SeatsTaken taken => Problems.SeatsTaken(
                $"Already taken: {string.Join(", ", taken.Seats)}."),
            CreateHoldResult.LostRace => Problems.SeatsTaken("Someone else just took one or more of these seats."),
            var other => throw new UnreachableException($"Unhandled result {other}."),
        };

    private static async Task<Results<Ok<ConfirmedHoldResponse>, ProblemHttpResult>> Confirm(
        Guid holdId, HoldService holds, CancellationToken ct) =>
        await holds.ConfirmAsync(holdId, ct) switch
        {
            ConfirmHoldResult.Confirmed confirmed => TypedResults.Ok(new ConfirmedHoldResponse(holdId, confirmed.Seats)),
            ConfirmHoldResult.NotFound => Problems.HoldNotFound(holdId),
            ConfirmHoldResult.Expired => Problems.HoldExpired(holdId),
            ConfirmHoldResult.SeatsChanged => Problems.SeatsTaken(
                "The seats changed while confirming. Check your hold and try again."),
            var other => throw new UnreachableException($"Unhandled result {other}."),
        };

    private static async Task<NoContent> Release(Guid holdId, HoldService holds, CancellationToken ct)
    {
        await holds.ReleaseAsync(holdId, ct);
        return TypedResults.NoContent();
    }

    private static ValidationProblem SeatsInvalid(string error) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["seats"] = [error] });
}
