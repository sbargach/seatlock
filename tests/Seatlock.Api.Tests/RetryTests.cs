using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;
using Seatlock.Api.Tests.Infrastructure;
using static Seatlock.Api.Tests.Infrastructure.SeatlockApiFixture;

namespace Seatlock.Api.Tests;

// The failures here are real SqlExceptions from the test SQL Server, so the retry sees exactly
// what it would see in production: a timeout (-2, transient) or a division by zero (8134, not).
[Collection(DatabaseCollection.Name)]
public class RetryTests(SeatlockApiFixture api)
{
    private const string Timeout = "WAITFOR DELAY '00:00:02'"; // runs with a 1 second command timeout
    private const string DivideByZero = "SELECT 1 / 0";

    [Fact]
    public async Task Hold_succeeds_when_the_first_attempt_hits_a_transient_sql_error()
    {
        var failFirstUpdate = new FailSeatUpdates(api.ConnectionString, Timeout, times: 1);
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await HoldAsync(ClientWith(failFirstUpdate), showtimeId, "F7", "F8");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, failFirstUpdate.Attempts);
        var held = (await api.GetSeatRowsAsync(showtimeId)).Where(s => s.Status == SeatStatus.Held);
        Assert.Equal(["F7", "F8"], held.Select(s => s.Seat.Label).Order());
    }

    [Fact]
    public async Task Gives_up_after_the_configured_number_of_retries()
    {
        var alwaysFail = new FailSeatUpdates(api.ConnectionString, Timeout, times: int.MaxValue);
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await HoldAsync(ClientWith(alwaysFail, maxRetryAttempts: 2), showtimeId, "F7");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(3, alwaysFail.Attempts); // the first try plus 2 retries
    }

    [Fact]
    public async Task Sql_errors_that_are_not_transient_are_not_retried()
    {
        var alwaysFail = new FailSeatUpdates(api.ConnectionString, DivideByZero, times: int.MaxValue);
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await HoldAsync(ClientWith(alwaysFail), showtimeId, "F7");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(1, alwaysFail.Attempts);
    }

    // The known gap: the commit went through, but the answer got lost on the way back.
    // The retry then sees its own change as someone else's and the client gets a 409,
    // while the seats sit in a hold nobody knows the id of until it expires.
    // Two seats, because EF only opens a transaction when there's more than one statement.
    [Fact]
    public async Task Hold_that_committed_before_the_connection_dropped_comes_back_as_409()
    {
        var failAfterCommit = new FailOnceAfterCommit(api.ConnectionString);
        var showtimeId = await api.CreateShowtimeAsync();

        var response = await HoldAsync(ClientWith(failAfterCommit), showtimeId, "F7", "F8");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.True(failAfterCommit.HasFailed);
        var f7 = (await api.GetSeatRowsAsync(showtimeId)).Single(s => s.Seat.Label == "F7");
        Assert.Equal(SeatStatus.Held, f7.Status);
    }

    [Fact]
    public async Task Confirm_is_safe_to_retry_after_a_dropped_commit()
    {
        var showtimeId = await api.CreateShowtimeAsync();
        var hold = await ReadAsync<HoldResponse>(await HoldAsync(api.CreateClient(), showtimeId, "G3", "G4"));
        var client = ClientWith(new FailOnceAfterCommit(api.ConnectionString));

        var first = await client.PostAsync($"/holds/{hold.HoldId}/confirm", null);
        var second = await client.PostAsync($"/holds/{hold.HoldId}/confirm", null);

        // Same story as the hold, but confirm already handles "it's sold, by me": the client's
        // own retry gets a 200.
        Assert.Equal(HttpStatusCode.Conflict, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    // Short delays so the tests don't sit waiting; the number of retries is what we check.
    private HttpClient ClientWith(IInterceptor interceptor, int maxRetryAttempts = 3) =>
        api.WithWebHostBuilder(b => b
                .UseSetting("SqlRetry:MaxRetryAttempts", maxRetryAttempts.ToString())
                .UseSetting("SqlRetry:MaxDelay", "00:00:00.050")
                .ConfigureTestServices(services =>
                    services.ConfigureDbContext<SeatlockDbContext>(o => o.AddInterceptors(interceptor))))
            .CreateClient();

    /// <summary>Runs SQL on a separate connection and lets its SqlException escape.</summary>
    private static async Task ThrowSqlErrorAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 1 };
        await command.ExecuteNonQueryAsync();
        throw new InvalidOperationException($"Expected '{sql}' to fail.");
    }

    private sealed class FailSeatUpdates(string connectionString, string failingSql, int times) : DbCommandInterceptor
    {
        public int Attempts { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken ct = default)
        {
            if (command.CommandText.Contains("UPDATE [ShowtimeSeats]"))
            {
                Attempts++;
                if (Attempts <= times)
                {
                    await ThrowSqlErrorAsync(connectionString, failingSql);
                }
            }

            return result;
        }
    }

    private sealed class FailOnceAfterCommit(string connectionString) : DbTransactionInterceptor
    {
        public bool HasFailed { get; private set; }

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken ct = default)
        {
            if (!HasFailed)
            {
                HasFailed = true;
                await ThrowSqlErrorAsync(connectionString, Timeout);
            }
        }
    }
}
