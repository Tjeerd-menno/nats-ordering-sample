namespace Shop.Contracts;

// JetStream events. Publish with MsgId = "{event}-{orderId}" so the stream de-duplicates retries.
// Consumers receive at least once and must be idempotent.

public sealed record OrderPlaced(string OrderId, string CustomerId, IReadOnlyList<OrderLine> Lines, ShippingAddress ShipTo, DateTimeOffset At);

public sealed record OrderCancelled(string OrderId, string CancelledBy, DateTimeOffset At);

public sealed record FulfillmentAccepted(string OrderId, DateTimeOffset At);

public sealed record FulfillmentRejected(string OrderId, string Reason, DateTimeOffset At);

public sealed record FulfillmentPacked(string OrderId, string HandledBy, DateTimeOffset At);

public sealed record FulfillmentShipped(string OrderId, string Carrier, string TrackingNumber, DateTimeOffset At);

// Inventory micro-service request/reply.

public sealed record ReserveStock(string OrderId, IReadOnlyList<StockLine> Lines);

public sealed record ReleaseStock(string OrderId);

public sealed record CommitStock(string OrderId);

public sealed record RestockItem(string Sku, int Quantity);

/// <summary>Business outcome. Transport faults surface as NATS service errors instead.</summary>
public sealed record InventoryResult(bool Success, string? Reason);

public sealed record StockList(IReadOnlyList<StockItem> Items);
