using Aspire.Hosting.ApplicationModel;
using Shop.Contracts;

// Fixed ports: OIDC redirect URIs and the issuer must be identical for browsers, services and tokens.
const int IssuerPort = 7400, IdentityConsolePort = 7401;
const int NatsManagerPort = 7410, NatsManagerApiPort = 7411;
const int ShopWebPort = 7420, OrderingPort = 7421, FulfillmentPort = 7422;
const int NatsPort = 7430, NatsMonitoringPort = 7431;
const string Issuer = "http://localhost:7400/";
const string IdentityConsole = "http://localhost:7401";
const string NatsManager = "http://localhost:7410";
const string IdentityVersion = "v1.1.0";

var builder = DistributedApplication.CreateBuilder(args);
string secretsFile = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../.local/identity.json"));

// Generated on first run (all four character classes, as OpenIdentityStack requires) and kept in Aspire's local secret store, so nothing has to be configured.
IResourceBuilder<ParameterResource> Password(string name, string description) => builder
    .AddParameter(name, new GenerateParameterDefault { MinLength = 20, MinLower = 2, MinUpper = 2, MinNumeric = 2, MinSpecial = 1 },
        secret: true, persist: true)
    .WithDescription(description);
// Letters only: nats.conf would parse a value that starts with a digit as a number.
IResourceBuilder<ParameterResource> NatsPassword(string name) => builder
    .AddParameter(name, new GenerateParameterDefault { MinLength = 32, Numeric = false, Special = false }, secret: true, persist: true);

var demoUserPassword = Password("demo-user-password", "Password of carla, wes, maya and pat (all @shop.example).");
var identityAdminPassword = Password("identity-admin-password", "Password of the OpenIdentityStack administrator, admin@localhost.dev.");
var natsManagerAdminPassword = Password("nats-manager-admin-password", "Break-glass NATS Manager login 'admin'. People normally sign in through OpenIdentityStack.");
var postgresPassword = Password("postgres-password", "PostgreSQL superuser.");
var natsShopPassword = NatsPassword("nats-shop-password");
var natsManagerPassword = NatsPassword("nats-manager-password");
var encryptionKey = builder.AddParameter("nats-manager-encryption-key", new GeneratedKey(32), secret: true, persist: true);

// --- Infrastructure -------------------------------------------------------------------------------------

var postgres = builder.AddPostgres("postgres", password: postgresPassword).WithDataVolume("shop-postgres-data");
var identityDb = postgres.AddDatabase("openidentitystack");
var orderingDb = postgres.AddDatabase("ordering-db", "ordering");
var fulfillmentDb = postgres.AddDatabase("fulfillment-db", "fulfillment");

var nats = builder.AddContainer("nats", "docker.io/library/nats", "2.15")
    .WithContainerFiles("/etc/nats", "nats")
    .WithArgs("-c", "/etc/nats/nats.conf")
    .WithVolume("shop-nats-data", "/data")
    .WithEnvironment("NATS_SHOP_PASSWORD", natsShopPassword)
    .WithEnvironment("NATS_MANAGER_PASSWORD", natsManagerPassword)
    .WithEndpoint(port: NatsPort, targetPort: 4222, scheme: "nats", name: "client")
    .WithHttpEndpoint(port: NatsMonitoringPort, targetPort: 8222, name: "monitoring")
    .WithHttpHealthCheck("/healthz", endpointName: "monitoring");
var natsUrl = nats.GetEndpoint("client");

// --- OpenIdentityStack ----------------------------------------------------------------------------------

var identityMigrator = builder.AddContainer("identity-migrator", "ghcr.io/tjeerd-menno/open-identity-stack-db-migrator", IdentityVersion)
    .WithReference(identityDb)
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("OpenIddict__Issuer", Issuer)
    .WithEnvironment("OpenIddict__Clients__ManagementWeb__RedirectUris__0", $"{IdentityConsole}/auth/callback")
    .WithEnvironment("OpenIddict__Clients__ManagementWeb__RedirectUris__1", $"{IdentityConsole}/auth/silent-callback")
    .WithEnvironment("OpenIddict__Clients__ManagementWeb__PostLogoutRedirectUris__0", $"{IdentityConsole}/")
    .WithEnvironment("Seed__DevelopmentData", "true")
    .WithEnvironment("Seed__DemoClients", "false")
    .WithEnvironment("Seed__AdministrativeAccess__BootstrapManagementWeb", "true")
    .WithEnvironment("Seed__DefaultAdmin__Password", identityAdminPassword)
    .WaitFor(identityDb);

var identity = builder.AddContainer("identity", "ghcr.io/tjeerd-menno/open-identity-stack-api", IdentityVersion)
    .WithReference(identityDb)
    .WithHttpEndpoint(port: IssuerPort, targetPort: 8080, name: "http")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment("OpenIddict__Issuer", Issuer)
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WaitForCompletion(identityMigrator);

builder.AddContainer("identity-console", "ghcr.io/tjeerd-menno/open-identity-stack-management-web", IdentityVersion)
    .WithHttpEndpoint(port: IdentityConsolePort, targetPort: 80, name: "http")
    .WithEnvironment("VITE_OIDC_AUTHORITY", Issuer.TrimEnd('/'))
    .WithEnvironment("VITE_API_BASE_URL", Issuer.TrimEnd('/'))
    .WithEnvironment("VITE_OIDC_CLIENT_ID", "management-web-client")
    .WaitFor(identity);

// Registers clients, permissions, roles and demo users, then stores the generated client secrets. The database
// reference is only for activating the demo users: OpenIdentityStack otherwise waits for an emailed link.
var identitySetup = builder.AddDotnetProject("identity-setup", "../Shop.Provisioner/Shop.Provisioner.csproj")
    .WithArgs("identity")
    .WithReference(identityDb)
    .WithEnvironment("Identity__Issuer", Issuer)
    .WithEnvironment("Identity__SecretsFile", secretsFile)
    .WithEnvironment("Identity__AdminPassword", identityAdminPassword)
    .WithEnvironment("Identity__DemoUserPassword", demoUserPassword)
    .WaitFor(identity);

// --- Shop -----------------------------------------------------------------------------------------------

IResourceBuilder<T> UseShopNats<T>(IResourceBuilder<T> service) where T : IResourceWithEnvironment, IResourceWithWaitSupport => service
    .WithEnvironment("Nats__Url", natsUrl)
    .WithEnvironment("Nats__Username", "shop")
    .WithEnvironment("Nats__Password", natsShopPassword)
    .WaitFor(nats);

IResourceBuilder<T> UseIdentity<T>(IResourceBuilder<T> service) where T : IResourceWithEnvironment, IResourceWithWaitSupport => service
    .WithEnvironment("Identity__Issuer", Issuer)
    .WithEnvironment("Identity__SecretsFile", secretsFile)
    .WaitForCompletion(identitySetup);

var inventory = UseShopNats(builder.AddDotnetProject("inventory", "../Shop.Inventory.Service/Shop.Inventory.Service.csproj"));

var ordering = UseIdentity(UseShopNats(builder
    .AddDotnetProject("ordering", "../Shop.Ordering.Api/Shop.Ordering.Api.csproj", options => options.ExcludeLaunchProfile = true)
    .WithHttpEndpoint(port: OrderingPort, name: "http")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithReference(orderingDb, connectionName: "ordering")
    .WaitFor(orderingDb)
    .WithHttpHealthCheck("/health")));

var fulfillment = UseIdentity(UseShopNats(builder
    .AddDotnetProject("fulfillment", "../Shop.Fulfillment.Api/Shop.Fulfillment.Api.csproj", options => options.ExcludeLaunchProfile = true)
    .WithHttpEndpoint(port: FulfillmentPort, name: "http")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithReference(fulfillmentDb, connectionName: "fulfillment")
    .WaitFor(fulfillmentDb)
    .WaitFor(inventory)
    .WithHttpHealthCheck("/health")));

UseIdentity(builder.AddDotnetProject("simulator", "../Shop.Simulator/Shop.Simulator.csproj"))
    .WithEnvironment("Simulator__OrderingUrl", ordering.GetEndpoint("http"))
    .WaitFor(ordering);

builder.AddViteApp("shop-web", "../shop-web")
    .WithEndpoint("http", endpoint => endpoint.Port = ShopWebPort)
    .WithReference(ordering)
    .WithReference(fulfillment)
    .WithEnvironment("VITE_OIDC_AUTHORITY", Issuer)
    .WithEnvironment("VITE_NATS_MANAGER_URL", NatsManager)
    .WaitFor(ordering)
    .WaitFor(fulfillment);

// --- NATS Manager, built from the pinned submodule ------------------------------------------------------

const string NatsManagerSource = "../../external/nats-manager-ui/src";
var natsManagerApi = builder
    .AddDotnetProject("nats-manager-api", $"{NatsManagerSource}/NatsManager.Web/NatsManager.Web.csproj", options => options.ExcludeLaunchProfile = true)
    .WithHttpEndpoint(port: NatsManagerApiPort, name: "http")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment("ConnectionStrings__DefaultConnection", $"Data Source={Path.Combine(Path.GetDirectoryName(secretsFile)!, "nats-manager.db")}")
    .WithEnvironment("Encryption__Key", encryptionKey)
    .WithEnvironment("BootstrapAdmin__Username", "admin")
    .WithEnvironment("BootstrapAdmin__Password", natsManagerAdminPassword)
    .WithEnvironment("CoreNats__Monitoring__BaseUrl", nats.GetEndpoint("monitoring"))
    .WithEnvironment("Oidc__Enabled", "true")
    .WithEnvironment("Oidc__Authority", Issuer)
    .WithEnvironment("Oidc__RequireHttpsMetadata", "false")
    .WithEnvironment("Oidc__ClientId", Access.Clients.NatsManager)
    // Evaluated when this resource starts, which is after identity-setup wrote the file.
    .WithEnvironment(context => context.EnvironmentVariables["Oidc__ClientSecret"] =
        File.Exists(secretsFile) ? IdentitySecrets.Load(secretsFile).NatsManager : "")
    .WithEnvironment("Oidc__PublicOrigin", NatsManager)
    .WithEnvironment("Oidc__AllowedRedirectOrigins__0", NatsManager)
    // The roles scope puts OpenIdentityStack roles in the ID token; the mappings turn them into NATS Manager
    // roles. There is no default role, so a user without a nats-* role can sign in but not see anything.
    .WithEnvironment("Oidc__Scopes__0", "roles")
    .WithEnvironment($"Oidc__RoleMappings__{Access.Roles.NatsAdmin}", "Administrator")
    .WithEnvironment($"Oidc__RoleMappings__{Access.Roles.NatsOperator}", "Operator")
    .WithEnvironment($"Oidc__RoleMappings__{Access.Roles.NatsViewer}", "ReadOnly")
    .WithHttpHealthCheck("/alive")
    .WaitFor(nats)
    .WaitForCompletion(identitySetup);

builder.AddViteApp("nats-manager", $"{NatsManagerSource}/NatsManager.Frontend")
    .WithEndpoint("http", endpoint => endpoint.Port = NatsManagerPort)
    .WithEnvironment("services__backend__http__0", natsManagerApi.GetEndpoint("http"))
    .WaitFor(natsManagerApi);

// Registers the shop's NATS server as an environment, so NATS Manager is useful at first sign-in.
builder.AddDotnetProject("nats-manager-setup", "../Shop.Provisioner/Shop.Provisioner.csproj")
    .WithArgs("nats-manager")
    .WithEnvironment("NatsManager__Url", natsManagerApi.GetEndpoint("http"))
    .WithEnvironment("NatsManager__AdminUsername", "admin")
    .WithEnvironment("NatsManager__AdminPassword", natsManagerAdminPassword)
    .WithEnvironment("NatsManager__MonitoringUrl", nats.GetEndpoint("monitoring"))
    .WithEnvironment("Nats__Url", natsUrl)
    .WithEnvironment("Nats__Username", "nats-manager")
    .WithEnvironment("Nats__Password", natsManagerPassword)
    .WaitFor(natsManagerApi);

await builder.Build().RunAsync();
