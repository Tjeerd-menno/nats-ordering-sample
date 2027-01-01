namespace Shop.Provisioner;

public sealed record NatsManagerOptions(Uri Url, string AdminUsername, string AdminPassword,
    string NatsUrl, string NatsUsername, string NatsPassword, string MonitoringUrl);

/// <summary>Registers the sample's NATS server as an environment in NATS Manager, signed in as its local administrator.</summary>
public sealed class NatsManagerProvisioner(NatsManagerOptions options, Func<HttpMessageHandler> newHandler, TextWriter log)
{
    public const string EnvironmentName = "Shop (local)";
    private const string Environments = "api/environments";
    private const string AntiforgeryHeader = "X-XSRF-TOKEN";

    private sealed record Created(Guid Id);
    private sealed record ListItem(Guid Id, string Name);
    private sealed record Details(string Description, string ServerUrl, string CredentialType, bool IsEnabled, bool IsProduction,
        string? MonitoringUrl, int? MonitoringPollingIntervalSeconds);
    private sealed record TestResult(bool Reachable);

    public async Task RunAsync()
    {
        using var http = new HttpClient(newHandler()) { BaseAddress = options.Url, Timeout = TimeSpan.FromSeconds(30) };
        await Http.WaitUntilHealthyAsync(http, "alive");
        var api = new JsonApi(http);
        await api.SendAsync(HttpMethod.Post, "api/auth/login", new { Username = options.AdminUsername, Password = options.AdminPassword });
        await UseAntiforgeryTokenAsync(http);

        ListItem? existing = (await api.ListAsync<ListItem>(Environments)).Find(item => item.Name == EnvironmentName);
        if (existing is null)
        {
            Created created = await api.SendAsync<Created>(HttpMethod.Post, Environments, Desired(null));
            await RequireReachableAsync(api, created.Id);
            log.WriteLine($"Registered environment {EnvironmentName}.");
            return;
        }

        // NATS Manager never returns a credential, so a failing connection is how a changed one shows.
        Details details = await api.GetAsync<Details>($"{Environments}/{existing.Id}");
        if (details is { IsEnabled: true, CredentialType: "UserPassword" }
            && details.ServerUrl == options.NatsUrl && details.MonitoringUrl == options.MonitoringUrl
            && await IsReachableAsync(api, existing.Id))
        {
            log.WriteLine($"Environment {EnvironmentName} is up to date.");
            return;
        }
        await api.SendAsync(HttpMethod.Put, $"{Environments}/{existing.Id}", Desired(details));
        await RequireReachableAsync(api, existing.Id);
        log.WriteLine($"Updated environment {EnvironmentName}.");
    }

    /// <summary>The token is bound to the signed-in user, so it is fetched after login.</summary>
    private static async Task UseAntiforgeryTokenAsync(HttpClient http)
    {
        using HttpResponseMessage me = await http.GetAsync("api/auth/me");
        if (me.Headers.TryGetValues(AntiforgeryHeader, out IEnumerable<string>? tokens))
        {
            http.DefaultRequestHeaders.Add(AntiforgeryHeader, tokens);
        }
    }

    private object Desired(Details? current) => new
    {
        Name = EnvironmentName,
        Description = current?.Description ?? "NATS server of the shop sample.",
        ServerUrl = options.NatsUrl,
        CredentialType = "UserPassword",
        Credential = $"{options.NatsUsername}:{options.NatsPassword}",
        IsProduction = current?.IsProduction ?? false,
        IsEnabled = true,
        options.MonitoringUrl,
        current?.MonitoringPollingIntervalSeconds,
    };

    private static async Task<bool> IsReachableAsync(JsonApi api, Guid id) =>
        (await api.SendAsync<TestResult>(HttpMethod.Post, $"{Environments}/{id}/test")).Reachable;

    private async Task RequireReachableAsync(JsonApi api, Guid id)
    {
        if (!await IsReachableAsync(api, id))
        {
            throw new ProvisioningException($"Environment {EnvironmentName} is saved, but NATS Manager cannot connect to {options.NatsUrl} with it.");
        }
    }
}
