using System.Text.Json.Serialization;

namespace Shop.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<OrderStatus>))]
public enum OrderStatus { Placed, Accepted, Rejected, Packed, Shipped, Cancelled }

[JsonConverter(typeof(JsonStringEnumConverter<FulfillmentStatus>))]
public enum FulfillmentStatus { ReadyToPack, Packed, Shipped, Rejected, Cancelled }

[JsonConverter(typeof(JsonStringEnumConverter<ReservationStatus>))]
public enum ReservationStatus { Reserved, Released, Committed }

public sealed record Product(string Sku, string Name, string Description, decimal UnitPrice);

public sealed record OrderLine(string Sku, string Name, int Quantity, decimal UnitPrice);

public sealed record ShippingAddress(string Recipient, string Street, string City, string PostalCode, string Country);

public sealed record OrderHistoryEntry(OrderStatus Status, DateTimeOffset At, string? Note);

public sealed record Order(
    string Id,
    string CustomerId,
    IReadOnlyList<OrderLine> Lines,
    ShippingAddress ShipTo,
    decimal Total,
    OrderStatus Status,
    DateTimeOffset PlacedAt,
    DateTimeOffset UpdatedAt,
    string? TrackingNumber,
    string? StatusReason,
    IReadOnlyList<OrderHistoryEntry> History);

public sealed record StockItem(string Sku, string Name, int OnHand, int Reserved)
{
    public int Available => OnHand - Reserved;
}

public sealed record StockLine(string Sku, int Quantity);

public sealed record Reservation(string OrderId, IReadOnlyList<StockLine> Lines, ReservationStatus Status);

public sealed record FulfillmentTask(
    string OrderId,
    IReadOnlyList<OrderLine> Lines,
    ShippingAddress ShipTo,
    FulfillmentStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? HandledBy,
    string? Carrier,
    string? TrackingNumber,
    string? Reason);

/// <summary>The fixed product range. Shared so ordering can price and inventory can seed the same SKUs.</summary>
public static class Catalog
{
    public static IReadOnlyList<Product> Products { get; } =
    [
        new("MUG-001", "Enamel mug", "350 ml camp mug, chip resistant.", 14.50m),
        new("TEE-002", "Logo T-shirt", "Organic cotton, unisex fit.", 24.00m),
        new("NTB-003", "Dot-grid notebook", "A5, 160 numbered pages.", 11.95m),
        new("BAG-004", "Canvas backpack", "18 litre roll-top backpack.", 69.00m),
        new("LMP-005", "Desk lamp", "Dimmable LED, warm to cool white.", 49.50m),
        new("KBD-006", "Mechanical keyboard", "Compact 75% layout, hot-swappable.", 119.00m),
    ];

    public static Product? Find(string sku) => Products.FirstOrDefault(p => p.Sku == sku);
}
