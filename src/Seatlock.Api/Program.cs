using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Seatlock.Api.Booking;
using Seatlock.Api.Data;
using Seatlock.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

builder.Services.AddDbContext<SeatlockDbContext>((services, options) =>
    options.UseSqlServer(services.GetRequiredService<IConfiguration>().GetConnectionString("Seatlock")));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<SeatlockOptions>()
    .BindConfiguration(SeatlockOptions.SectionName)
    .Validate(o => o.HoldDuration > TimeSpan.Zero, "Seatlock:HoldDuration must be positive.")
    .ValidateOnStart();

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

app.MapHealthChecks("/health");
app.MapShowtimeEndpoints();
app.MapHoldEndpoints();

app.Run();
