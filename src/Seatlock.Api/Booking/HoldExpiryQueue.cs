using Azure.Messaging.ServiceBus;

namespace Seatlock.Api.Booking;

public record HoldExpiryMessage(Guid HoldId);

public sealed partial class HoldExpiryQueue(ServiceBusSender sender, ILogger<HoldExpiryQueue> logger)
{
    public const string Name = "hold-expiry";

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(3);

    // Service Bus delivers by its own clock. Arrive early and the hold hasn't expired yet.
    private static readonly TimeSpan ClockMargin = TimeSpan.FromSeconds(5);

    public async Task ScheduleAsync(Guid holdId, DateTimeOffset expiresAt)
    {
        var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(new HoldExpiryMessage(holdId)));
        using var timeout = new CancellationTokenSource(SendTimeout);

        try
        {
            await sender.ScheduleMessageAsync(message, expiresAt + ClockMargin, timeout.Token);
        }
        catch (Exception ex)
        {
            // The hold is already saved and still expires by time, so this isn't worth failing the request.
            LogScheduleFailed(ex, holdId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not schedule the expiry of hold {HoldId}.")]
    private partial void LogScheduleFailed(Exception ex, Guid holdId);
}
