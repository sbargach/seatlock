using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Azure;

namespace Seatlock.Api.Booking;

public static class BookingSetup
{
    public static IServiceCollection AddBooking(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SeatlockOptions>()
            .BindConfiguration(SeatlockOptions.SectionName)
            .Validate(o => o.HoldDuration > TimeSpan.Zero, "Seatlock:HoldDuration must be positive.")
            .ValidateOnStart();

        services.AddAzureClients(azure => azure.AddServiceBusClient(configuration.GetSection("ServiceBus")));
        services.AddSingleton(provider =>
            provider.GetRequiredService<ServiceBusClient>().CreateSender(HoldExpiryQueue.Name));
        services.AddSingleton<HoldExpiryQueue>();
        services.AddHostedService<HoldExpiryConsumer>();

        services.AddScoped<HoldService>();

        return services;
    }
}
