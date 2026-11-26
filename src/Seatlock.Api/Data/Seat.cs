namespace Seatlock.Api.Data;

/// <summary>A physical seat in an auditorium. It doesn't know anything about showtimes.</summary>
public class Seat
{
    public int Id { get; set; }
    public int AuditoriumId { get; set; }
    public required string Row { get; set; }
    public int Number { get; set; }

    public string Label => $"{Row}{Number}";
}
