namespace Seatlock.Api.Data;

public class SqlRetryOptions
{
    public const string SectionName = "SqlRetry";

    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(5);
}
