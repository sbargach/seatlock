using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Seatlock.Api.Data;

/// <summary>
/// Ready means: we can reach SQL Server. Without it the API can't answer anything useful,
/// so a load balancer should stop sending traffic to this instance until it's back.
/// </summary>
public class DatabaseHealthCheck(SeatlockDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Can't connect to the database.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Can't connect to the database.", ex);
        }
    }
}
