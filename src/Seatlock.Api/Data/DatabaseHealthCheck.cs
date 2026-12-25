using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Seatlock.Api.Data;

public class DatabaseHealthCheck(SeatlockDbContext db) : IHealthCheck
{
    // SqlClient ignores the cancellation token while it's connecting, so it needs its own limit.
    private const int TimeoutSeconds = 3;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var latestMigration = db.GetService<IMigrationsAssembly>().Migrations.Keys.Max();

        try
        {
            // Not through the DbContext, that would add the retries. The platform already asks again.
            var connectionString = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
            {
                ConnectTimeout = TimeoutSeconds,
            }.ConnectionString;

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(ct);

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
