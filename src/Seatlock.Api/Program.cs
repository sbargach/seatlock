using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Seatlock.Api.Booking;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));

builder.Services.AddOptions<SqlRetryOptions>()
    .BindConfiguration(SqlRetryOptions.SectionName)
    .Validate(o => o.MaxRetryAttempts is >= 1 and <= 10, "SqlRetry:MaxRetryAttempts must be between 1 and 10.")
    .Validate(o => o.MaxDelay > TimeSpan.Zero, "SqlRetry:MaxDelay must be positive.")
    .ValidateOnStart();
builder.Services.AddSeatlockDatabase();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<SeatlockOptions>()
    .BindConfiguration(SeatlockOptions.SectionName)
    .Validate(o => o.HoldDuration > TimeSpan.Zero, "Seatlock:HoldDuration must be positive.")
    .ValidateOnStart();
builder.Services.AddScoped<HoldService>();

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await app.Services.MigrateAndSeedAsync();
}

// Live: the process is up and answering. Restart it if this fails. No database check on purpose,
// otherwise a database hiccup makes the platform restart every instance at once.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
// Ready: the process can do its job, so it may get traffic.
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapShowtimeEndpoints();
app.MapHoldEndpoints();

app.Run();
