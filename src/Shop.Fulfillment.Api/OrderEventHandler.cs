using Microsoft.EntityFrameworkCore;
using NATS.Client.Services;
using Shop.Contracts;
using Shop.Persistence;

namespace Shop.Fulfillment.Api;

/// <summary>Applies order events to the database. Each method may run again for the same event.</summary>
internal sealed class OrderEventHandler(FulfillmentDbContext db, InventoryClient inventory, TimeProvider clock)
{
    public async Task PlacedAsync(OrderPlaced order, CancellationToken cancellationToken)
    {
        if (await db.Tasks.AnyAsync(task => task.OrderId == order.OrderId, cancellationToken))
        {
            return;
        }

        string? rejection;
        try
        {
            InventoryResult result = await inventory.ReserveAsync(order.OrderId, order.Lines, cancellationToken);
            rejection = result.Success ? null : result.Reason ?? "The stock could not be reserved.";
        }
        catch (NatsSvcEndpointException exception) when (exception.Code == 400)
        {
            rejection = exception.Message; // Trying again cannot help, for example an unknown SKU.
        }

        DateTimeOffset now = clock.GetUtcNow();
        db.Tasks.Add(WarehouseTask.Create(order, rejection, now));
        if (rejection is null)
        {
            db.Enqueue($"{nameof(FulfillmentAccepted)}-{order.OrderId}", Topology.Subjects.FulfillmentAccepted(order.OrderId),
                new FulfillmentAccepted(order.OrderId, now), now);
        }
        else
        {
            db.Enqueue($"{nameof(FulfillmentRejected)}-{order.OrderId}", Topology.Subjects.FulfillmentRejected(order.OrderId),
                new FulfillmentRejected(order.OrderId, rejection, now), now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Returns false when the order has no task yet, so the event must be delivered again later.</summary>
    public async Task<bool> CancelledAsync(OrderCancelled cancellation, CancellationToken cancellationToken)
    {
        // Inventory decides the race with shipping: an order is either released here or committed by ship, never both.
        // A lost race means the order has left the building and the task stays as it is.
        if (!(await inventory.ReleaseAsync(cancellation.OrderId, cancellationToken)).Success)
        {
            return true;
        }

        WarehouseTask? task = await db.Tasks.FindAsync([cancellation.OrderId], cancellationToken);
        if (task is null)
        {
            return false;
        }

        // Packing at the same moment makes this save fail on xmin; the redelivered event then cancels the packed task.
        task.TryCancel("The order was cancelled.", clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
