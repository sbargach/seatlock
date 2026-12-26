using System.Text.Json;
using Azure.Messaging.ServiceBus;

namespace Seatlock.Api.Booking;

public sealed partial class HoldExpiryConsumer(
    ServiceBusClient client, IServiceScopeFactory scopes, ILogger<HoldExpiryConsumer> logger) : IHostedService, IAsyncDisposable
{
    public const string UnreadableReason = "UnreadableMessage";

    private readonly ServiceBusProcessor _processor = client.CreateProcessor(
        HoldExpiryQueue.Name, new ServiceBusProcessorOptions { MaxConcurrentCalls = 4 });

    public Task StartAsync(CancellationToken ct)
    {
        _processor.ProcessMessageAsync += HandleAsync;
        _processor.ProcessErrorAsync += LogErrorAsync;
        return _processor.StartProcessingAsync(ct);
    }

    public Task StopAsync(CancellationToken ct) => _processor.StopProcessingAsync(ct);

    public ValueTask DisposeAsync() => _processor.DisposeAsync();

    private async Task HandleAsync(ProcessMessageEventArgs args)
    {
        if (!TryReadHoldId(args.Message.Body, out var holdId))
        {
            await args.DeadLetterMessageAsync(
                args.Message, UnreadableReason, cancellationToken: args.CancellationToken);
            LogUnreadable(args.Message.MessageId);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var holds = scope.ServiceProvider.GetRequiredService<HoldService>();
        var released = await holds.ExpireAsync(holdId, args.CancellationToken);

        if (released > 0)
        {
            LogExpired(holdId, released);
        }
    }

    private static bool TryReadHoldId(BinaryData body, out Guid holdId)
    {
        try
        {
            holdId = body.ToObjectFromJson<HoldExpiryMessage>()?.HoldId ?? Guid.Empty;
        }
        catch (JsonException)
        {
            holdId = Guid.Empty;
        }

        return holdId != Guid.Empty;
    }

    private Task LogErrorAsync(ProcessErrorEventArgs args)
    {
        LogProcessingFailed(args.Exception, args.ErrorSource);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Hold {HoldId} expired, {SeatCount} seat(s) released.")]
    private partial void LogExpired(Guid holdId, int seatCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message {MessageId} has no readable hold id, moved to the dead-letter queue.")]
    private partial void LogUnreadable(string messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Hold expiry queue failed during {Source}.")]
    private partial void LogProcessingFailed(Exception ex, ServiceBusErrorSource source);
}
