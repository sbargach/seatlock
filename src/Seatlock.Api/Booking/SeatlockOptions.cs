namespace Seatlock.Api.Booking;

public class SeatlockOptions
{
    public const string SectionName = "Seatlock";

    public TimeSpan HoldDuration { get; set; } = TimeSpan.FromMinutes(8);
}
