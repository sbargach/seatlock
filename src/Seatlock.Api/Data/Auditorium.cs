namespace Seatlock.Api.Data;

public class Auditorium
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public List<Seat> Seats { get; set; } = [];

    /// <summary>Creates an auditorium with a simple rectangular layout, e.g. rows "ABC" x 10 seats.</summary>
    public static Auditorium WithSeats(string name, string rows, int seatsPerRow)
    {
        var auditorium = new Auditorium { Name = name };

        foreach (var row in rows)
        {
            for (var number = 1; number <= seatsPerRow; number++)
            {
                auditorium.Seats.Add(new Seat { Row = row.ToString(), Number = number });
            }
        }

        return auditorium;
    }
}
