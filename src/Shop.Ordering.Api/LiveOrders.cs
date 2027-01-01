using NATS.Client.Core;
using Shop.Contracts;

namespace Shop.Ordering.Api;

/// <summary>Tells connected browsers about committed changes over core NATS. Best effort: nothing is stored.</summary>
public sealed partial class LiveOrders(INatsConnection nats, ILogger<LiveOrders> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>Call after the commit. Never throws and ignores the caller's cancellation: the change is already a fact.</summary>
    public async Task PublishAsync(Order order)
    {
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            await nats.PublishAsync(Topology.Subjects.LiveOrder(order.CustomerId, order.Id), order, cancellationToken: timeout.Token);
        }
        catch (Exception exception)
        {
            LogPublishFailed(exception, order.Id);
        }
    }

    /// <summary>Changes of one customer's orders, or of all orders when <paramref name="customerId"/> is null.</summary>
    public ValueTask<INatsSub<Order>> SubscribeAsync(string? customerId, CancellationToken cancellationToken) =>
        nats.SubscribeCoreAsync<Order>(
            customerId is null ? Topology.Subjects.LiveOrdersAll : Topology.Subjects.LiveOrdersFor(customerId),
            cancellationToken: cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live update for order {OrderId} was not published.")]
    private partial void LogPublishFailed(Exception exception, string orderId);
}
