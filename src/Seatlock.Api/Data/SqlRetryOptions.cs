namespace Seatlock.Api.Data;

/// <summary>How hard we retry when SQL Server has a short hiccup. Set under "SqlRetry" in appsettings.json.</summary>
public class SqlRetryOptions
{
    public const string SectionName = "SqlRetry";

    /// <summary>Retries after the first attempt. 3 means at most 4 tries in total.</summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>Longest wait between two tries. The wait doubles every time until it hits this.</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(5);
}
