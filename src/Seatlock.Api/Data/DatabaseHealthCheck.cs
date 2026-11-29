using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Seatlock.Api.Data;

/// <summary>
/// Ready means: we can reach SQL Server. Without it the API can't answer anything useful,
/// so a load balancer should stop sending traffic to this instance until it's back.
/// </summary>
public class DatabaseHealthCheck(IConfiguration configuration) : IHealthCheck
{
    // SqlClient doesn't stop opening a connection when the token is cancelled, so without this
    // a probe waits the full default connect timeout (15s) when SQL Server is down.
    private const int TimeoutSeconds = 3;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            // Its own connection instead of the DbContext: no EF retries (the platform already
            // asks again every few seconds) and a short timeout of its own.
            var connectionString = new SqlConnectionStringBuilder(configuration.GetConnectionString("Seatlock"))
            {
                ConnectTimeout = TimeoutSeconds,
            }.ConnectionString;

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(ct);

            await using var command = new SqlCommand("SELECT 1", connection) { CommandTimeout = TimeoutSeconds };
            await command.ExecuteScalarAsync(ct);

            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Can't connect to the database.", ex);
        }
    }
}
