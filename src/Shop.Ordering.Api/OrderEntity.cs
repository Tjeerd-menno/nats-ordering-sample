using Shop.Contracts;

namespace Shop.Ordering.Api;

public sealed class OrderEntity
{
    public required string Id { get; init; }
    public required string CustomerId { get; init; }
    public required List<OrderLine> Lines { get; init; }
    public required ShippingAddress ShipTo { get; init; }
    public required decimal Total { get; init; }
    public required DateTimeOffset PlacedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public OrderStatus Status { get; private set; }
    public string? TrackingNumber { get; private set; }
    public string? StatusReason { get; private set; }
    public List<OrderHistoryEntry> History { get; private set; } = [];

    /// <summary>PostgreSQL's xmin.</summary>
    public uint Version { get; private set; }

    public static OrderEntity Place(string customerId, IEnumerable<StockLine> lines, ShippingAddress shipTo, DateTimeOffset now)
    {
        List<OrderLine> priced = [.. lines.Select(line =>
        {
            Product product = Catalog.Find(line.Sku) ?? throw new ArgumentException($"Unknown SKU '{line.Sku}'.", nameof(lines));
            return new OrderLine(product.Sku, product.Name, line.Quantity, product.UnitPrice);
        })];
        return new OrderEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            CustomerId = customerId,
            Lines = priced,
            ShipTo = shipTo,
            Total = priced.Sum(line => line.Quantity * line.UnitPrice),
            PlacedAt = now,
            UpdatedAt = now,
            Status = OrderStatus.Placed,
            History = [new OrderHistoryEntry(OrderStatus.Placed, now, null)],
        };
    }

    /// <summary>Returns false, changing nothing, when the lifecycle does not allow the move.</summary>
    public bool TryMove(OrderStatus to, DateTimeOffset at, string? note = null, string? trackingNumber = null)
    {
        if (!OrderLifecycle.CanMove(Status, to))
        {
            return false;
        }

        Status = to;
        UpdatedAt = at.ToUniversalTime();
        TrackingNumber = trackingNumber ?? TrackingNumber;
        StatusReason = to is OrderStatus.Rejected or OrderStatus.Cancelled ? note : null;
        History.Add(new OrderHistoryEntry(to, UpdatedAt, note));
        return true;
    }

    public Order ToContract() =>
        new(Id, CustomerId, Lines, ShipTo, Total, Status, PlacedAt, UpdatedAt, TrackingNumber, StatusReason, History);
}
