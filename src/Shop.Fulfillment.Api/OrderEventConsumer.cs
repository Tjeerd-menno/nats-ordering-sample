using System.Text.Json;
using NATS.Client.JetStream;
using Shop.Contracts;

namespace Shop.Fulfillment.Api;

/// <summary>Reads the durable "fulfillment-orders" consumer: ack when done, NAK to retry, terminate what can never be read.</summary>
internal sealed partial class OrderEventConsumer(INatsJSContext jetStream, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<OrderEventConsumer> logger) : BackgroundService
{
    private static readonly string PlacedPrefix = Topology.Subjects.OrderPlaced("");
    private static readonly string CancelledPrefix = Topology.Subjects.OrderCancelled("");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                INatsJSConsumer consumer = await jetStream.GetConsumerAsync(
                    Topology.Streams.Orders, Topology.Consumers.FulfillmentOrders, stoppingToken);
                await foreach (INatsJSMsg<byte[]> message in consumer.ConsumeAsync<byte[]>(cancellationToken: stoppingToken))
                {
                    await HandleAsync(message, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogConsumeFailed(exception);
                await Task.Delay(TimeSpan.FromSeconds(3), clock, stoppingToken);
            }
        }
    }

    internal async Task HandleAsync(INatsJSMsg<byte[]> message, CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            OrderEventHandler handler = scope.ServiceProvider.GetRequiredService<OrderEventHandler>();
            bool done = true;
            if (message.Subject.StartsWith(PlacedPrefix, StringComparison.Ordinal))
            {
                await handler.PlacedAsync(Read<OrderPlaced>(message.Data,
                    order => order is { OrderId.Length: > 0, ShipTo: not null, Lines.Count: > 0 }), cancellationToken);
            }
            else if (message.Subject.StartsWith(CancelledPrefix, StringComparison.Ordinal))
            {
                done = await handler.CancelledAsync(Read<OrderCancelled>(message.Data, order => order.OrderId is { Length: > 0 }), cancellationToken);
            }

            await (done ? message.AckAsync(cancellationToken: cancellationToken) : RetryLaterAsync(message, cancellationToken));
        }
        catch (JsonException exception)
        {
            LogTerminated(message.Subject, exception);
            await message.AckTerminateAsync(new AckOpts { TerminateReason = "Unreadable payload" }, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogRetry(message.Subject, exception);
            await RetryLaterAsync(message, cancellationToken);
        }
    }

    /// <summary>1, 2, 4 ... 60 s: the consumer's ten deliveries then span about four minutes of outage.</summary>
    private static ValueTask RetryLaterAsync(INatsJSMsg<byte[]> message, CancellationToken cancellationToken) =>
        message.NakAsync(new AckOpts
        {
            NakDelay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, (message.Metadata?.NumDelivered ?? 1) - 1))),
        }, cancellationToken);

    private static T Read<T>(byte[]? payload, Func<T, bool> isComplete) where T : class =>
        JsonSerializer.Deserialize<T>(payload) is { } value && isComplete(value)
            ? value
            : throw new JsonException($"The payload is not a complete {typeof(T).Name}.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading order events failed; reconnecting.")]
    private partial void LogConsumeFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handling {Subject} failed; it will be delivered again.")]
    private partial void LogRetry(string subject, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dropped unreadable message on {Subject}.")]
    private partial void LogTerminated(string subject, Exception exception);
}
