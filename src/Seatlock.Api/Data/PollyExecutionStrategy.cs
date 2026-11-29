using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Polly;

namespace Seatlock.Api.Data;

/// <summary>
/// EF runs every query and every SaveChanges through its execution strategy. This one hands
/// that work to the Polly pipeline, so a retry redoes the whole query or the whole SaveChanges.
/// </summary>
public sealed class PollyExecutionStrategy(ExecutionStrategyDependencies dependencies, ResiliencePipeline pipeline)
    : IExecutionStrategy
{
    // EF can call the strategy again from inside an operation that is already running under it.
    // Only the outermost call retries, otherwise one failure would be retried 3 x 3 times.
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
                    // The error came after the work may already have been committed. EF knows how to
                    // check that for some operations; if it did go through, don't do it a second time.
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

    // A retry can only redo what it can see. With a transaction opened by hand, half of that
    // transaction ran before this call, so retrying just this part would be wrong.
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
