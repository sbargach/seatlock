using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Polly;

namespace Seatlock.Api.Data;

public sealed class PollyExecutionStrategy(ExecutionStrategyDependencies dependencies, ResiliencePipeline pipeline)
    : IExecutionStrategy
{
    // EF nests these calls. Only the outermost one retries, or one failure is retried 3 x 3 times.
    private static readonly AsyncLocal<bool> InProgress = new();

    public bool RetriesOnFailure => true;

    private DbContext Context => dependencies.CurrentContext.Context;

    public TResult Execute<TState, TResult>(
        TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        if (InProgress.Value)
        {
            return operation(Context, state);
        }

        EnsureNoOpenTransaction();
        InProgress.Value = true;
        try
        {
            return pipeline.Execute(() =>
            {
                try
                {
                    return operation(Context, state);
                }
                catch (Exception ex) when (verifySucceeded is not null && SqlRetryPipeline.IsTransient(ex))
                {
                    var check = verifySucceeded(Context, state);
                    if (check.IsSuccessful)
                    {
                        return check.Result;
                    }

                    throw;
                }
            });
        }
        finally
        {
            InProgress.Value = false;
        }
    }

    public async Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        if (InProgress.Value)
        {
            return await operation(Context, state, cancellationToken);
        }

        EnsureNoOpenTransaction();
        InProgress.Value = true;
        try
        {
            return await pipeline.ExecuteAsync(async ct =>
            {
                try
                {
                    return await operation(Context, state, ct);
                }
                catch (Exception ex) when (verifySucceeded is not null && SqlRetryPipeline.IsTransient(ex))
                {
                    // It may have been committed before the connection dropped.
                    var check = await verifySucceeded(Context, state, ct);
                    if (check.IsSuccessful)
                    {
                        return check.Result;
                    }

                    throw;
                }
            }, cancellationToken);
        }
        finally
        {
            InProgress.Value = false;
        }
    }

    private void EnsureNoOpenTransaction()
    {
        if (Context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "Retries can't work inside a transaction you opened yourself. " +
                "Put the whole transaction inside Database.CreateExecutionStrategy().ExecuteAsync(...).");
        }
    }
}
