using Microsoft.AspNetCore.Http.HttpResults;

namespace Seatlock.Api.Endpoints;

/// <summary>The error responses the endpoints share, so the wording stays the same everywhere.</summary>
internal static class Problems
{
    public static ProblemHttpResult ShowtimeNotFound(int showtimeId) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Showtime not found",
        detail: $"There is no showtime with id {showtimeId}.");

    public static ProblemHttpResult SeatsTaken(string detail) => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Seats not available",
        detail: detail);

    public static ProblemHttpResult HoldNotFound(Guid holdId) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Hold not found",
        detail: $"Hold {holdId} does not exist, was released, or its seats went to someone else after it expired.");

    public static ProblemHttpResult HoldExpired(Guid holdId) => TypedResults.Problem(
        statusCode: StatusCodes.Status410Gone,
        title: "Hold expired",
        detail: $"Hold {holdId} has expired. Pick your seats again.");
}
