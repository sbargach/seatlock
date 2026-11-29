using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace Seatlock.Api.Data;

/// <summary>
/// The Polly retry for database calls. Only retries SQL errors that mean "try again later",
/// never errors that will fail the same way the next time (a typo in SQL, a broken constraint).
/// </summary>
public sealed partial class SqlRetryPipeline
{
    // First wait. After that it doubles (with some randomness) up to SqlRetryOptions.MaxDelay.
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(1);

    // SQL Server and Azure SQL error numbers for a dropped connection, a failover, throttling,
    // a deadlock or a timeout.
    private static readonly HashSet<int> TransientErrorNumbers =
    [
        -2,     // timeout
        64, 233, 10053, 10054, 10060, // connection dropped by the network or the server
        1205,   // chosen as deadlock victim
        4060,   // database not available (yet), e.g. right after a failover
        10928, 10929, // resource limits reached (Azure SQL)
        40197, 40501, 40613, // service busy or database moving to another node (Azure SQL)
        49918, 49919, 49920, // too many requests (Azure SQL)
    ];

    private readonly ILogger<SqlRetryPipeline> _logger;

    public SqlRetryPipeline(IOptions<SqlRetryOptions> options, ILogger<SqlRetryPipeline> logger)
    {
        _logger = logger;
        var settings = options.Value;

        Pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                // SaveChanges wraps the SqlException in a DbUpdateException, queries throw it as is.
                ShouldHandle = new PredicateBuilder()
                    .Handle<SqlException>(IsTransient)
                    .Handle<DbUpdateException>(IsTransient),
                MaxRetryAttempts = settings.MaxRetryAttempts,
                Delay = BaseDelay,
                MaxDelay = settings.MaxDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    var sql = AsSqlException(args.Outcome.Exception)!;
                    var retry = args.AttemptNumber + 1;
                    LogRetry(sql.Number, sql.Message, retry, settings.MaxRetryAttempts, args.RetryDelay.TotalMilliseconds);
                    return default;
                },
            })
            .Build();
    }

    public ResiliencePipeline Pipeline { get; }

    public static bool IsTransient(Exception ex) =>
        AsSqlException(ex) is { } sql && TransientErrorNumbers.Contains(sql.Number);

    private static SqlException? AsSqlException(Exception? ex) => ex switch
    {
        SqlException sql => sql,
        DbUpdateException { InnerException: SqlException sql } => sql,
        _ => null,
    };

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "SQL error {ErrorNumber} ({ErrorMessage}). Retry {Retry} of {MaxRetries} in {DelayMs:0} ms.")]
    private partial void LogRetry(int errorNumber, string errorMessage, int retry, int maxRetries, double delayMs);
}
