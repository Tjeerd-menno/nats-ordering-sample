namespace Shop.Contracts;

/// <summary>Every NATS name used by the shop. Services and tests must use these constants.</summary>
public static class Topology
{
    public static class Streams
    {
        public const string Orders = "ORDERS";
        public const string Fulfillment = "FULFILLMENT";
    }

    /// <summary>Durable JetStream consumers, named after the service that owns them.</summary>
    public static class Consumers
    {
        /// <summary>On ORDERS: fulfillment reacts to placed and cancelled orders.</summary>
        public const string FulfillmentOrders = "fulfillment-orders";

        /// <summary>On FULFILLMENT: ordering projects progress onto the order.</summary>
        public const string OrderingProgress = "ordering-progress";
    }

    public static class Subjects
    {
        public const string OrdersAll = "shop.orders.>";
        public const string FulfillmentAll = "shop.fulfillment.>";

        public static string OrderPlaced(string orderId) => $"shop.orders.placed.{orderId}";
        public static string OrderCancelled(string orderId) => $"shop.orders.cancelled.{orderId}";

        public static string FulfillmentAccepted(string orderId) => $"shop.fulfillment.accepted.{orderId}";
        public static string FulfillmentRejected(string orderId) => $"shop.fulfillment.rejected.{orderId}";
        public static string FulfillmentPacked(string orderId) => $"shop.fulfillment.packed.{orderId}";
        public static string FulfillmentShipped(string orderId) => $"shop.fulfillment.shipped.{orderId}";

        /// <summary>Core NATS (not persisted): latest order state for connected browsers.</summary>
        public const string LiveOrdersAll = "shop.live.orders.>";
        public static string LiveOrder(string customerId, string orderId) => $"shop.live.orders.{customerId}.{orderId}";
        public static string LiveOrdersFor(string customerId) => $"shop.live.orders.{customerId}.>";
    }

    /// <summary>Request/reply endpoints of the "inventory" NATS micro-service.</summary>
    public static class Inventory
    {
        public const string ServiceName = "inventory";
        public const string ServiceVersion = "1.0.0";
        public const string QueueGroup = "inventory";
        public const string List = "shop.inventory.list";
        public const string Reserve = "shop.inventory.reserve";
        public const string Release = "shop.inventory.release";
        public const string Commit = "shop.inventory.commit";
        public const string Restock = "shop.inventory.restock";
    }

    public static class Buckets
    {
        /// <summary>KV. Key = SKU, value = <see cref="StockItem"/>. Owned by inventory.</summary>
        public const string Stock = "shop-stock";

        /// <summary>KV. Key = orderId, value = <see cref="Reservation"/>. Owned by inventory; makes reserve/release/commit idempotent.</summary>
        public const string Reservations = "shop-reservations";

        /// <summary>Object store. Name = "{orderId}.txt". Owned by fulfillment.</summary>
        public const string PackingSlips = "shop-packing-slips";
    }
}
