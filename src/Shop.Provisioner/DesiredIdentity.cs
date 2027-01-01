using Shop.Contracts;
using static Shop.Contracts.Access;

namespace Shop.Provisioner;

public sealed record Permission(string Key, string DisplayName);
public sealed record Role(string Name, string DisplayName, string[] Permissions);
public sealed record DemoUser(string Email, string DisplayName, string[] Roles);

/// <summary>What a client may use at the shop API: for its signed-in user, and for itself without a user.</summary>
public sealed record Ceiling(string[] DelegatedPermissions, string[] ApplicationPermissions);

public sealed record OAuthSettings(string Profile, string ClientType, string[] AllowedGrantTypes, string[] AllowedScopes,
    string[] RedirectUris, string[] PostLogoutRedirectUris, bool RequirePkce, bool RequireConsent = false);

public sealed record Client(string ClientId, string DisplayName, OAuthSettings OAuth, Ceiling? Ceiling);

/// <summary>The Identity section of docs/contracts.md as data.</summary>
public static class DesiredIdentity
{
    public const string OwnerGroup = "shop-owners";

    public static readonly Permission[] Permissions =
    [
        new(Access.Permissions.OrderRead, "Read orders"),
        new(Access.Permissions.OrderCreate, "Place orders"),
        new(Access.Permissions.OrderCancel, "Cancel orders"),
        new(Access.Permissions.OrderManage, "Manage orders of all customers"),
        new(Access.Permissions.FulfillmentRead, "Read fulfillment tasks"),
        new(Access.Permissions.FulfillmentProcess, "Pack and ship orders"),
        new(Access.Permissions.InventoryRead, "Read stock"),
        new(Access.Permissions.InventoryRestock, "Restock products"),
    ];

    private static readonly string[] AllPermissions = [.. Permissions.Select(permission => permission.Key)];

    public static readonly Role[] Roles =
    [
        new(Access.Roles.Customer, "Shop customer",
            [Access.Permissions.OrderRead, Access.Permissions.OrderCreate, Access.Permissions.OrderCancel]),
        new(Access.Roles.Warehouse, "Shop warehouse",
            [Access.Permissions.FulfillmentRead, Access.Permissions.FulfillmentProcess, Access.Permissions.InventoryRead]),
        new(Access.Roles.Manager, "Shop manager", AllPermissions),
        new(Access.Roles.NatsAdmin, "NATS administrator", []),
        new(Access.Roles.NatsOperator, "NATS operator", []),
        new(Access.Roles.NatsViewer, "NATS viewer", []),
    ];

    // First-party clients, so nobody is asked for consent.
    public static readonly Client[] Clients =
    [
        new(Access.Clients.Web, "Shop", new("SinglePage", "Public", ["authorization_code"], ["openid", "profile", "email", Scope],
            ["http://localhost:7420/auth/callback", "http://localhost:7420/auth/silent-callback"], ["http://localhost:7420/"], RequirePkce: true),
            new(AllPermissions, [])),
        new(Access.Clients.NatsManager, "NATS Manager", new("Web", "Confidential", ["authorization_code"], ["openid", "profile", "email", "roles"],
            ["http://localhost:7410/signin-oidc"], ["http://localhost:7410/signout-callback-oidc"], RequirePkce: true), null),
        Machine(Access.Clients.Simulator, "Shop simulator", [Access.Permissions.OrderRead, Access.Permissions.OrderCreate, Access.Permissions.OrderCancel]),
        Machine(Audience, "Shop API (introspection)", []),
    ];

    public static readonly DemoUser[] Users =
    [
        new("carla@shop.example", "Carla Customer", [Access.Roles.Customer]),
        new("wes@shop.example", "Wes Warehouse", [Access.Roles.Warehouse, Access.Roles.NatsViewer]),
        new("maya@shop.example", "Maya Manager", [Access.Roles.Manager, Access.Roles.NatsOperator]),
        new("pat@shop.example", "Pat Platform", [Access.Roles.NatsAdmin]),
    ];

    private static Client Machine(string clientId, string displayName, string[] permissions) => new(clientId, displayName,
        new("MachineToMachine", "Confidential", ["client_credentials"], [Scope], [], [], RequirePkce: false), new([], permissions));
}
