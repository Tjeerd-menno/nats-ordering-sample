using Shop.Provisioner;

// Both commands compare first and only write differences, so the AppHost can run them on every start.
try
{
    switch (args)
    {
        case ["identity"]:
            var activation = new DemoUserActivation(Required("ConnectionStrings__openidentitystack"));
            await new IdentityProvisioner(new IdentityOptions(
                BaseUri(Optional("Identity__Issuer", "http://localhost:7400/")),
                Required("Identity__SecretsFile"),
                Optional("Identity__AdminEmail", "admin@localhost.dev"),
                Required("Identity__AdminPassword"),
                Required("Identity__DemoUserPassword")), Http.NewHandler, activation.ActivateAsync, Console.Out).RunAsync();
            return 0;

        case ["nats-manager"]:
            await new NatsManagerProvisioner(new NatsManagerOptions(
                BaseUri(Optional("NatsManager__Url", "http://localhost:7410/")),
                Required("NatsManager__AdminUsername"),
                Required("NatsManager__AdminPassword"),
                Required("Nats__Url"),
                Required("Nats__Username"),
                Required("Nats__Password"),
                Required("NatsManager__MonitoringUrl")), Http.NewHandler, Console.Out).RunAsync();
            return 0;

        default:
            Console.Error.WriteLine("Usage: Shop.Provisioner identity | nats-manager");
            return 2;
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Provisioning failed: {exception.Message}");
    return 1;
}

static string Optional(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

static string Required(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value
        : throw new ProvisioningException($"Environment variable {name} is not set.");

static Uri BaseUri(string value) => new(value.TrimEnd('/') + "/");
