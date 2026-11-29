using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Seatlock.Api.Data;

/// <summary>
/// Ready means: we can reach SQL Server and the database has the schema this version needs.
/// Without that the API can't answer anything useful, so a load balancer should stop sending
/// traffic to this instance until it's fixed.
/// </summary>
public class DatabaseHealthCheck(IConfiguration configuration, SeatlockDbContext db) : IHealthCheck
{
    // SqlClient doesn't stop opening a connection when the token is cancelled, so without this
    // a probe waits the full default connect timeout (15s) when SQL Server is down.
    private const int TimeoutSeconds = 3;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        // The newest migration this build knows about. Read from the assembly, no database call.
        // A newer migration in the database is fine: that's the old version still running
        // while the migrator already ran for the next one.
        var latestMigration = db.GetService<IMigrationsAssembly>().Migrations.Keys.Max();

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

            // IF instead of one SELECT: on a database that was never migrated the history table
            // doesn't exist, and SQL Server only complains about that if the query actually runs.
            await using var command = new SqlCommand(
                """
                IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
                    SELECT 0;
                ELSE
                    SELECT COUNT(*) FROM [__EFMigrationsHistory] WHERE [MigrationId] = @latest;
                """,
                connection)
            { CommandTimeout = TimeoutSeconds };
            command.Parameters.Add("@latest", SqlDbType.NVarChar, 150).Value = latestMigration ?? "";

            if ((int)(await command.ExecuteScalarAsync(ct))! != 1)
            {
                return HealthCheckResult.Unhealthy($"The database is missing migration {latestMigration}. Run the migrator.");
            }

            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Can't connect to the database.", ex);
        }
    }
}
