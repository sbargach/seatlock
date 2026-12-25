using Azure.Messaging.ServiceBus;

namespace Seatlock.Api.Booking;

public sealed partial class HoldExpiryConsumer(
    ServiceBusClient client, IServiceScopeFactory scopes, ILogger<HoldExpiryConsumer> logger) : IHostedService, IAsyncDisposable
{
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
        var message = args.Message.Body.ToObjectFromJson<HoldExpiryMessage>()!;

        await using var scope = scopes.CreateAsyncScope();
        var holds = scope.ServiceProvider.GetRequiredService<HoldService>();
        var released = await holds.ExpireAsync(message.HoldId, args.CancellationToken);

        if (released > 0)
        {
            LogExpired(message.HoldId, released);
        }
    }

    private Task LogErrorAsync(ProcessErrorEventArgs args)
    {
        LogProcessingFailed(args.Exception, args.ErrorSource);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Hold {HoldId} expired, {SeatCount} seat(s) released.")]
    private partial void LogExpired(Guid holdId, int seatCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Hold expiry queue failed during {Source}.")]
    private partial void LogProcessingFailed(Exception ex, ServiceBusErrorSource source);
}
