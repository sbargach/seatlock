using Microsoft.EntityFrameworkCore;

namespace Seatlock.Api.Data;

public static class DatabaseSetup
{
    /// <summary>The DbContext, with every database call going through the Polly retry.</summary>
    public static IServiceCollection AddSeatlockDatabase(this IServiceCollection services)
    {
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
