namespace Seatlock.Api.Booking;

public class SeatlockOptions
{
    public const string SectionName = "Seatlock";

    /// <summary>How long a seat stays held before someone else can take it.</summary>
    public TimeSpan HoldDuration { get; set; } = TimeSpan.FromMinutes(8);
}
