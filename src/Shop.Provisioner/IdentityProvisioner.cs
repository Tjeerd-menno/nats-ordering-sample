using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Shop.Contracts;

namespace Shop.Provisioner;

public sealed record IdentityOptions(Uri Issuer, string SecretsFile, string AdminEmail, string AdminPassword, string DemoUserPassword);

/// <summary>Brings OpenIdentityStack to <see cref="DesiredIdentity"/> through its Admin API, as its development administrator.</summary>
public sealed class IdentityProvisioner(IdentityOptions options, Func<HttpMessageHandler> newHandler, Func<Guid, Task> activateUser, TextWriter log)
{
    private const string Applications = "api/admin/applications";
    private const string Registry = "api/admin/application-permissions/applications";
    private const string RolesPath = "api/admin/roles";
    private const string UsersPath = "api/admin/users";

    private int changes;

    public async Task RunAsync()
    {
        using HttpClient http = NewClient();
        await Http.WaitUntilHealthyAsync(http, "health");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetAdminTokenAsync());
        var api = new JsonApi(http);

        await ReconcileNamespaceAsync(api);
        Guid resourceId = await ReconcileResourceAsync(api);
        Dictionary<string, Guid> roles = await ReconcileRolesAsync(api);
        Dictionary<string, Guid> clients = await ReconcileClientsAsync(api, resourceId);
        await ReconcileSecretsAsync(api, clients);
        await ReconcileUsersAsync(api, roles);
        log.WriteLine(changes == 0 ? "Identity is up to date." : $"Identity is ready, {changes} change(s) made.");
    }

    private async Task<string> GetAdminTokenAsync()
    {
        using HttpClient browser = NewClient();
        var session = new OidcSession(browser);
        if (!await session.SignInAsync(options.AdminEmail, options.AdminPassword))
        {
            throw new ProvisioningException($"OpenIdentityStack refused the password of {options.AdminEmail}. "
                + "The migrator sets it only when it creates the account: use the original password or start with an empty identity database.");
        }
        return (await session.GetTokensAsync("management-web-client", "http://localhost:7401/auth/callback", "openid ois.admin")).AccessToken;
    }

    private sealed record Group(Guid Id, string Name);
    private sealed record Registration(Guid Id, string ApplicationIdentifier);
    private sealed record RegisteredPermission(string PermissionKey, string DisplayName);
    private sealed record RegistrationDetails(string DisplayName, string Status, uint ConcurrencyToken, RegisteredPermission[] Permissions);

    private async Task ReconcileNamespaceAsync(JsonApi api)
    {
        const string displayName = "Shop";
        // OpenIdentityStack keeps keys relative to their namespace: shop:order:read is order:read in shop.
        Permission[] permissions = [.. DesiredIdentity.Permissions
            .Select(permission => permission with { Key = permission.Key[(Access.PermissionNamespace.Length + 1)..] })];
        var manifest = new
        {
            SchemaVersion = "1.0.0",
            Application = new { Id = Access.PermissionNamespace, DisplayName = displayName, Version = "1.0.0" },
            Permissions = permissions,
        };

        Registration? existing = (await api.ListAsync<Registration>(Registry))
            .Find(registration => registration.ApplicationIdentifier == Access.PermissionNamespace);
        if (existing is null)
        {
            Group owner = (await api.ListAsync<Group>("api/admin/groups")).Find(group => group.Name == DesiredIdentity.OwnerGroup)
                ?? await ChangeAsync<Group>($"Created group {DesiredIdentity.OwnerGroup}", api, HttpMethod.Post, "api/admin/groups",
                    new { Name = DesiredIdentity.OwnerGroup, Description = "Owns the shop permission namespace." });
            await ChangeAsync($"Registered permission namespace {Access.PermissionNamespace}", api, HttpMethod.Post, Registry,
                new { Manifest = manifest, OwnerId = owner.Id, OwnerType = "Group" });
            return;
        }

        string path = $"{Registry}/{existing.Id}";
        RegistrationDetails details = await api.GetAsync<RegistrationDetails>(path);
        if (details.Status != "Active")
        {
            await ChangeAsync($"Enabled permission namespace {Access.PermissionNamespace}", api, HttpMethod.Post, $"{path}/enable",
                new { AcknowledgeDependencies = true, details.ConcurrencyToken });
            details = await api.GetAsync<RegistrationDetails>(path);
        }
        if (details.DisplayName != displayName
            || !Same(details.Permissions.Select(permission => new Permission(permission.PermissionKey, permission.DisplayName)), permissions))
        {
            await ChangeAsync($"Updated permission namespace {Access.PermissionNamespace}", api, HttpMethod.Post, $"{path}/manifest",
                new { Manifest = manifest, details.ConcurrencyToken });
        }
    }

    private sealed record Resource(Guid Id, string Audience, string Scope, string DisplayName, string[] PermissionNamespaces, bool Enabled, long Revision);

    private async Task<Guid> ReconcileResourceAsync(JsonApi api)
    {
        const string displayName = "Shop API";
        string[] namespaces = [Access.PermissionNamespace];
        object Desired(long? revision) => new
        {
            Access.Audience,
            Access.Scope,
            DisplayName = displayName,
            PermissionNamespaces = namespaces,
            Enabled = true,
            ExpectedRevision = revision,
        };

        Resource? existing = Array.Find(await api.GetAsync<Resource[]>($"{Applications}/resources"), resource => resource.Scope == Access.Scope);
        if (existing is null)
        {
            return (await ChangeAsync<Resource>($"Created protected resource {Access.Audience}", api, HttpMethod.Post,
                $"{Applications}/resources", Desired(null))).Id;
        }
        if (existing.Audience != Access.Audience)
        {
            throw new ProvisioningException($"Scope {Access.Scope} belongs to {existing.Audience}; an audience cannot be changed.");
        }
        if (existing is not { Enabled: true, DisplayName: displayName } || !Same(existing.PermissionNamespaces, namespaces))
        {
            await ChangeAsync($"Updated protected resource {Access.Audience}", api, HttpMethod.Put,
                $"{Applications}/resources/{existing.Id}", Desired(existing.Revision));
        }
        return existing.Id;
    }

    private sealed record ExistingRole(Guid Id, string Name, string DisplayName, string[] Permissions, bool IsActive);

    private async Task<Dictionary<string, Guid>> ReconcileRolesAsync(JsonApi api)
    {
        List<ExistingRole> existing = await api.ListAsync<ExistingRole>($"{RolesPath}?includeInactive=true");
        var ids = new Dictionary<string, Guid>();
        foreach (Role role in DesiredIdentity.Roles)
        {
            ExistingRole? current = existing.Find(candidate => candidate.Name == role.Name);
            if (current is null)
            {
                current = await ChangeAsync<ExistingRole>($"Created role {role.Name}", api, HttpMethod.Post, RolesPath, role);
            }
            else if (current.DisplayName != role.DisplayName || !Same(current.Permissions, role.Permissions))
            {
                await ChangeAsync($"Updated role {role.Name}", api, HttpMethod.Put, $"{RolesPath}/{current.Id}",
                    new { role.DisplayName, role.Permissions });
            }
            if (!current.IsActive)
            {
                await ChangeAsync($"Enabled role {role.Name}", api, HttpMethod.Post, $"{RolesPath}/{current.Id}/enable");
            }
            ids.Add(role.Name, current.Id);
        }
        return ids;
    }

    private sealed record ApplicationSummary(Guid Id, string ClientId, string DisplayName, string Status);
    private sealed record Grant(Guid ResourceId, string[] DelegatedPermissions, string[] ApplicationPermissions, long Revision);

    private async Task<Dictionary<string, Guid>> ReconcileClientsAsync(JsonApi api, Guid resourceId)
    {
        List<ApplicationSummary> existing = await api.ListAsync<ApplicationSummary>(Applications);
        var ids = new Dictionary<string, Guid>();
        foreach (Client client in DesiredIdentity.Clients)
        {
            OAuthSettings oauth = client.OAuth;
            ApplicationSummary? current = existing.Find(candidate => candidate.ClientId == client.ClientId);
            if (current is null)
            {
                current = await ChangeAsync<ApplicationSummary>($"Created client {client.ClientId}", api, HttpMethod.Post, Applications, new
                {
                    client.ClientId,
                    client.DisplayName,
                    oauth.Profile,
                    oauth.ClientType,
                    oauth.AllowedGrantTypes,
                    oauth.AllowedScopes,
                    oauth.RedirectUris,
                    oauth.PostLogoutRedirectUris,
                    oauth.RequirePkce,
                    oauth.RequireConsent,
                });
            }
            else if (!Same(await api.GetAsync<OAuthSettings>($"{Applications}/{current.Id}"), oauth))
            {
                await ChangeAsync($"Updated client {client.ClientId}", api, HttpMethod.Put, $"{Applications}/{current.Id}/oauth", oauth);
            }
            if (current.DisplayName != client.DisplayName)
            {
                await ChangeAsync($"Renamed client {client.ClientId}", api, HttpMethod.Patch, $"{Applications}/{current.Id}", new { client.DisplayName });
            }
            if (current.Status != "Active")
            {
                await ChangeAsync($"Enabled client {client.ClientId}", api, HttpMethod.Post, $"{Applications}/{current.Id}/enable");
            }
            if (client.Ceiling is { } ceiling)
            {
                await ReconcileGrantAsync(api, client.ClientId, $"{Applications}/{current.Id}/resource-grants", resourceId, ceiling);
            }
            ids.Add(client.ClientId, current.Id);
        }
        return ids;
    }

    private async Task ReconcileGrantAsync(JsonApi api, string clientId, string path, Guid resourceId, Ceiling ceiling)
    {
        Grant? existing = Array.Find(await api.GetAsync<Grant[]>(path), grant => grant.ResourceId == resourceId);
        if (existing is null
            || !Same(existing.DelegatedPermissions, ceiling.DelegatedPermissions)
            || !Same(existing.ApplicationPermissions, ceiling.ApplicationPermissions))
        {
            await ChangeAsync($"Set permission ceiling of {clientId}", api, HttpMethod.Put, $"{path}/{resourceId}",
                new { ceiling.DelegatedPermissions, ceiling.ApplicationPermissions, ExpectedRevision = existing?.Revision });
        }
    }

    /// <summary>OpenIdentityStack shows a secret once, so one that is missing here or no longer works is replaced.</summary>
    private async Task ReconcileSecretsAsync(JsonApi api, Dictionary<string, Guid> clients)
    {
        IdentitySecrets? stored = LoadSecrets();
        var current = new IdentitySecrets(
            ShopApi: await EnsureAsync(Access.Audience, stored?.ShopApi),
            Simulator: await EnsureAsync(Access.Clients.Simulator, stored?.Simulator),
            NatsManager: await EnsureAsync(Access.Clients.NatsManager, stored?.NatsManager));
        if (current != stored)
        {
            current.Save(options.SecretsFile);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(options.SecretsFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            log.WriteLine($"Wrote client secrets to {options.SecretsFile}");
        }

        async Task<string> EnsureAsync(string clientId, string? secret) =>
            !string.IsNullOrEmpty(secret) && await SecretWorksAsync(clientId, secret)
                ? secret
                : (await ChangeAsync<NewSecret>($"Issued a new secret for {clientId}", api, HttpMethod.Post,
                    $"{Applications}/{clients[clientId]}/credentials/client-secrets",
                    new { Description = "Shop.Provisioner", RevokeExisting = true })).ClientSecret;
    }

    private sealed record NewSecret(string ClientSecret);

    private IdentitySecrets? LoadSecrets()
    {
        try
        {
            return IdentitySecrets.Load(options.SecretsFile);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Every client may call introspection, so a made-up token tests the secret without side effects.</summary>
    private async Task<bool> SecretWorksAsync(string clientId, string secret)
    {
        using HttpClient http = NewClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = secret,
            ["token"] = "not-a-token",
        });
        using HttpResponseMessage response = await http.PostAsync("connect/introspect", form);
        return response.StatusCode switch
        {
            HttpStatusCode.OK => true,
            HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest => false,
            _ => throw new ProvisioningException($"Introspection returned {(int)response.StatusCode} for {clientId}."),
        };
    }

    private sealed record User(Guid Id, string Email, string Status);
    private sealed record UserRoles(ExistingRole[] Roles);

    private async Task ReconcileUsersAsync(JsonApi api, Dictionary<string, Guid> roles)
    {
        List<User> existing = await api.ListAsync<User>(UsersPath);
        foreach (DemoUser user in DesiredIdentity.Users)
        {
            User? current = existing.Find(candidate => string.Equals(candidate.Email, user.Email, StringComparison.OrdinalIgnoreCase));
            current ??= await ChangeAsync<User>($"Created user {user.Email}", api, HttpMethod.Post, UsersPath,
                new { user.Email, user.DisplayName, Password = options.DemoUserPassword });
            if (current.Status == "PendingVerification")
            {
                await activateUser(current.Id);
                Changed($"Activated user {user.Email} without email verification");
            }
            else if (current.Status == "Disabled")
            {
                await ChangeAsync($"Enabled user {user.Email}", api, HttpMethod.Post, $"{UsersPath}/{current.Id}/enable");
            }

            using HttpClient browser = NewClient();
            if (!await new OidcSession(browser).SignInAsync(user.Email, options.DemoUserPassword))
            {
                await ChangeAsync($"Reset the password of {user.Email}", api, HttpMethod.Post, $"{UsersPath}/{current.Id}/reset-password",
                    new { NewPassword = options.DemoUserPassword });
            }

            string path = $"{UsersPath}/{current.Id}/roles";
            Dictionary<string, Guid> assigned = (await api.GetAsync<UserRoles>(path)).Roles.ToDictionary(role => role.Name, role => role.Id);
            foreach (string role in user.Roles.Except(assigned.Keys))
            {
                await ChangeAsync($"Gave {user.Email} role {role}", api, HttpMethod.Post, $"{path}/{roles[role]}");
            }
            foreach (string role in assigned.Keys.Except(user.Roles))
            {
                await ChangeAsync($"Took role {role} from {user.Email}", api, HttpMethod.Delete, $"{path}/{assigned[role]}");
            }
        }
    }

    private HttpClient NewClient() => new(newHandler()) { BaseAddress = options.Issuer, Timeout = TimeSpan.FromSeconds(30) };

    private async Task<T> ChangeAsync<T>(string what, JsonApi api, HttpMethod method, string path, object body)
    {
        T result = await api.SendAsync<T>(method, path, body);
        Changed(what);
        return result;
    }

    private async Task ChangeAsync(string what, JsonApi api, HttpMethod method, string path, object? body = null)
    {
        await api.SendAsync(method, path, body);
        Changed(what);
    }

    private void Changed(string what)
    {
        changes++;
        log.WriteLine(what);
    }

    private static bool Same<T>(IEnumerable<T> left, IEnumerable<T> right) => left.ToHashSet().SetEquals(right);

    private static bool Same(OAuthSettings left, OAuthSettings right) =>
        left.Profile == right.Profile && left.ClientType == right.ClientType
        && left.RequirePkce == right.RequirePkce && left.RequireConsent == right.RequireConsent
        && Same(left.AllowedGrantTypes, right.AllowedGrantTypes) && Same(left.AllowedScopes, right.AllowedScopes)
        && Same(left.RedirectUris, right.RedirectUris) && Same(left.PostLogoutRedirectUris, right.PostLogoutRedirectUris);
}
