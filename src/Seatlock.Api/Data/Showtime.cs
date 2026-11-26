namespace Seatlock.Api.Data;

public class Showtime
{
    public int Id { get; set; }
    public int AuditoriumId { get; set; }
    public Auditorium Auditorium { get; set; } = null!;
    public required string MovieTitle { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public List<ShowtimeSeat> Seats { get; set; } = [];

    /// <summary>
    /// Creates a showtime with one ShowtimeSeat row per seat in the auditorium.
    /// The auditorium's seats must be loaded.
    /// </summary>
    public static Showtime Schedule(Auditorium auditorium, string movieTitle, DateTimeOffset startsAt) => new()
    {
        Auditorium = auditorium,
        MovieTitle = movieTitle,
        StartsAt = startsAt,
        Seats = auditorium.Seats.Select(seat => new ShowtimeSeat { Seat = seat }).ToList(),
    };
}
