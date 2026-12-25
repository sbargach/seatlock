using Microsoft.EntityFrameworkCore;

namespace Seatlock.Api.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddSeatlockDatabase(this IServiceCollection services)
    {
        services.AddOptions<SqlRetryOptions>()
            .BindConfiguration(SqlRetryOptions.SectionName)
            .Validate(o => o.MaxRetryAttempts is >= 1 and <= 10, "SqlRetry:MaxRetryAttempts must be between 1 and 10.")
            .Validate(o => o.MaxDelay > TimeSpan.Zero, "SqlRetry:MaxDelay must be positive.")
            .ValidateOnStart();
        services.AddSingleton<SqlRetryPipeline>();

        services.AddDbContext<SeatlockDbContext>((provider, options) =>
        {
            var retry = provider.GetRequiredService<SqlRetryPipeline>();
            options.UseSqlServer(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("Seatlock"),
                sql => sql.ExecutionStrategy(dependencies => new PollyExecutionStrategy(dependencies, retry.Pipeline)));
        });

        return services;
    }
}
