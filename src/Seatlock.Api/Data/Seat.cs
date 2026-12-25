namespace Seatlock.Api.Data;

public class Seat
{
    public int Id { get; set; }
    public int AuditoriumId { get; set; }
    public required string Row { get; set; }
    public int Number { get; set; }

    public string Label => $"{Row}{Number}";
}
