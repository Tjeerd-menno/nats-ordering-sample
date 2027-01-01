using System.Security.Cryptography;
using Shop.Contracts;

namespace Shop.Fulfillment.Api;

/// <summary>
/// The warehouse work for one order: ReadyToPack, Packed, Shipped, or closed as Rejected or Cancelled.
/// A transition that is not allowed returns false and changes nothing.
/// </summary>
internal sealed class WarehouseTask
{
    private WarehouseTask()
    {
    }

    public string OrderId { get; private init; } = null!;
    public List<WarehouseTaskLine> Lines { get; private init; } = [];
    public ShippingAddress ShipTo { get; private init; } = null!;
    public FulfillmentStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string? HandledBy { get; private set; }
    public string? Carrier { get; private set; }
    public string? TrackingNumber { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>A null <paramref name="rejection"/> means the stock is reserved.</summary>
    public static WarehouseTask Create(OrderPlaced order, string? rejection, DateTimeOffset now) => new()
    {
        OrderId = order.OrderId,
        Lines = [.. order.Lines.Select(line => new WarehouseTaskLine(line.Sku, line.Name, line.Quantity, line.UnitPrice))],
        ShipTo = order.ShipTo,
        Status = rejection is null ? FulfillmentStatus.ReadyToPack : FulfillmentStatus.Rejected,
        Reason = rejection,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public bool TryPack(string handledBy, DateTimeOffset now)
    {
        if (Status != FulfillmentStatus.ReadyToPack)
        {
            return false;
        }

        (Status, HandledBy, UpdatedAt) = (FulfillmentStatus.Packed, handledBy, now);
        return true;
    }

    public bool TryShip(string handledBy, string carrier, DateTimeOffset now)
    {
        if (Status != FulfillmentStatus.Packed)
        {
            return false;
        }

        (Status, HandledBy, Carrier, UpdatedAt) = (FulfillmentStatus.Shipped, handledBy, carrier, now);
        TrackingNumber = $"SHOP-{RandomNumberGenerator.GetString("0123456789ABCDEFGHJKMNPQRSTVWXYZ", 12)}";
        return true;
    }

    public bool TryCancel(string reason, DateTimeOffset now)
    {
        if (Status is not (FulfillmentStatus.ReadyToPack or FulfillmentStatus.Packed))
        {
            return false;
        }

        (Status, Reason, UpdatedAt) = (FulfillmentStatus.Cancelled, reason, now);
        return true;
    }

    public FulfillmentTask ToContract() => new(OrderId,
        [.. Lines.Select(line => new OrderLine(line.Sku, line.Name, line.Quantity, line.UnitPrice))],
        ShipTo, Status, CreatedAt, UpdatedAt, HandledBy, Carrier, TrackingNumber, Reason);
}

internal sealed class WarehouseTaskLine(string sku, string name, int quantity, decimal unitPrice)
{
    public int Id { get; private set; }
    public string Sku { get; private set; } = sku;
    public string Name { get; private set; } = name;
    public int Quantity { get; private set; } = quantity;
    public decimal UnitPrice { get; private set; } = unitPrice;
}
