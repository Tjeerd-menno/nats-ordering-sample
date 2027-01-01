using System.Buffers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Shop.Contracts;

namespace Shop.Ordering.Api;

/// <summary>Projects warehouse events onto orders. At least once: the lifecycle drops repeats and late events.</summary>
public sealed partial class ProgressConsumer(INatsJSContext jetStream, IServiceScopeFactory scopes, LiveOrders live,
    ILogger<ProgressConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    // A small batch: everything fetched must be handled within the consumer's AckWait.
    private static readonly NatsJSConsumeOpts Batch = new() { MaxMsgs = 20 };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                INatsJSConsumer consumer = await jetStream.GetConsumerAsync(Topology.Streams.Fulfillment,
                    Topology.Consumers.OrderingProgress, stoppingToken);
                await foreach (INatsJSMsg<byte[]> message in consumer.ConsumeAsync<byte[]>(opts: Batch, cancellationToken: stoppingToken))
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
            }

            await Task.Delay(RetryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public async Task HandleAsync(INatsJSMsg<byte[]> message, CancellationToken cancellationToken)
    {
        if (Progress.Read(message.Subject, message.Data) is not { } progress)
        {
            LogUnreadable(message.Subject);
            await message.AckTerminateAsync(cancellationToken: cancellationToken);
            return;
        }

        try
        {
            await ApplyAsync(progress, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogRetry(exception, message.Subject);
            await message.NakAsync(new AckOpts { NakDelay = RetryDelay }, cancellationToken);
            return;
        }

        await message.AckAsync(cancellationToken: cancellationToken);
    }

    private async Task ApplyAsync(Progress progress, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        OrderingDbContext db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        OrderEntity? order = await db.Orders.SingleOrDefaultAsync(order => order.Id == progress.OrderId, cancellationToken);
        if (order is null)
        {
            // Orders are committed before they are announced, so this is another database's order.
            LogUnknownOrder(progress.OrderId, progress.Status);
        }
        else if (order.TryMove(progress.Status, progress.At, progress.Note, progress.TrackingNumber))
        {
            await db.SaveChangesAsync(cancellationToken);
            await live.PublishAsync(order.ToContract());
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consuming warehouse progress failed; restarting.")]
    private partial void LogConsumeFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Terminated unreadable message on {Subject}.")]
    private partial void LogUnreadable(string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Applying {Subject} failed; it will be redelivered.")]
    private partial void LogRetry(Exception exception, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped progress for unknown order {OrderId} ({Status}).")]
    private partial void LogUnknownOrder(string orderId, OrderStatus status);
}

/// <summary>What any of the four warehouse events means for an order.</summary>
public sealed record Progress(string OrderId, OrderStatus Status, DateTimeOffset At, string? Note = null, string? TrackingNumber = null)
{
    /// <summary>Returns null when the subject is unknown or the payload is not the event it announces.</summary>
    public static Progress? Read(string subject, byte[]? payload)
    {
        string id = subject[(subject.LastIndexOf('.') + 1)..];
        Progress? progress = null;
        try
        {
            if (subject == Topology.Subjects.FulfillmentAccepted(id))
            {
                progress = Event<FulfillmentAccepted>() is { } e ? new(e.OrderId, OrderStatus.Accepted, e.At) : null;
            }
            else if (subject == Topology.Subjects.FulfillmentRejected(id))
            {
                progress = Event<FulfillmentRejected>() is { } e ? new(e.OrderId, OrderStatus.Rejected, e.At, e.Reason) : null;
            }
            else if (subject == Topology.Subjects.FulfillmentPacked(id))
            {
                progress = Event<FulfillmentPacked>() is { } e ? new(e.OrderId, OrderStatus.Packed, e.At) : null;
            }
            else if (subject == Topology.Subjects.FulfillmentShipped(id))
            {
                progress = Event<FulfillmentShipped>() is { } e
                    ? new(e.OrderId, OrderStatus.Shipped, e.At, $"Shipped with {e.Carrier}", e.TrackingNumber) : null;
            }
        }
        catch (Exception exception) when (exception is JsonException or NatsException)
        {
            return null;
        }

        return progress?.OrderId == id ? progress : null;

        TEvent? Event<TEvent>() => NatsClientDefaultSerializer<TEvent>.Default.Deserialize(new ReadOnlySequence<byte>(payload ?? []));
    }
}
