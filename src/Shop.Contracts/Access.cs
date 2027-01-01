namespace Shop.Contracts;

/// <summary>Identity names registered in OpenIdentityStack by Shop.Provisioner.</summary>
public static class Access
{
    public const string PermissionNamespace = "shop";
    public const string Scope = "shop.api";

    /// <summary>Protected resource audience. The introspection client uses the same value as its client id.</summary>
    public const string Audience = "urn:sample:shop";

    public static class Permissions
    {
        public const string OrderRead = "shop:order:read";
        public const string OrderCreate = "shop:order:create";
        public const string OrderCancel = "shop:order:cancel";

        /// <summary>See and cancel orders of every customer, not only one's own.</summary>
        public const string OrderManage = "shop:order:manage";
        public const string FulfillmentRead = "shop:fulfillment:read";
        public const string FulfillmentProcess = "shop:fulfillment:process";
        public const string InventoryRead = "shop:inventory:read";
        public const string InventoryRestock = "shop:inventory:restock";
    }

    public static class Roles
    {
        public const string Customer = "shop-customer";
        public const string Warehouse = "shop-warehouse";
        public const string Manager = "shop-manager";

        // Mapped to NATS Manager's built-in roles by Oidc:RoleMappings in the AppHost.
        public const string NatsAdmin = "nats-admin";
        public const string NatsOperator = "nats-operator";
        public const string NatsViewer = "nats-viewer";
    }

    public static class Clients
    {
        public const string Web = "shop-web";
        public const string Simulator = "shop-simulator";
        public const string NatsManager = "nats-manager";
    }
}
