using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace Shop.Provisioner.Tests;

/// <summary>The part of OpenIdentityStack the provisioner uses, in memory. Records every Admin API write.</summary>
internal sealed class FakeIssuer(string password) : HttpMessageHandler
{
    private const string Admin = "/api/admin/";
    private readonly Dictionary<string, string> challenges = [];
    private readonly Dictionary<string, string> secrets = [];
    private readonly Dictionary<string, JsonArray> grants = [];

    public JsonArray Groups { get; } = [];
    public JsonArray Registrations { get; } = [];
    public JsonArray Resources { get; } = [];
    public JsonArray Roles { get; } = [];
    public JsonArray Applications { get; } = [];
    public JsonArray Users { get; } = [];
    public List<string> Writes { get; } = [];

    /// <summary>A new, still pending user cannot sign in, like in OpenIdentityStack.</summary>
    public Task ActivateAsync(Guid id)
    {
        Find(Users, id.ToString())["status"] = "Active";
        return Task.CompletedTask;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath;
        if (path.StartsWith(Admin, StringComparison.Ordinal))
        {
            (request.Headers.Authorization?.Parameter).ShouldBe("admin-token");
            JsonNode? body = request.Content is null ? null : await request.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
            if (request.Method != HttpMethod.Get)
            {
                Writes.Add($"{request.Method} {path[Admin.Length..]}");
            }
            return Json(Handle(request.Method.Method, path[Admin.Length..], body));
        }

        var form = HttpUtility.ParseQueryString(request.Content is null ? request.RequestUri.Query : await request.Content.ReadAsStringAsync(cancellationToken));
        switch (path)
        {
            case "/health":
                return new(HttpStatusCode.OK);
            case "/Account/Login" when request.Method == HttpMethod.Get:
                return new(HttpStatusCode.OK) { Content = new StringContent("""<input name="__RequestVerificationToken" value="xsrf" />""") };
            case "/Account/Login":
                form["__RequestVerificationToken"].ShouldBe("xsrf");
                bool active = form["Email"] == "admin@localhost.dev" || (string?)Users.Single(user => (string?)user!["email"] == form["Email"])!["status"] == "Active";
                return active && form["Password"] == password ? RedirectTo("/") : new(HttpStatusCode.OK);
            case "/connect/authorize":
                challenges["the-code"] = form["code_challenge"]!;
                return RedirectTo($"{form["redirect_uri"]}?code=the-code&state={form["state"]}");
            case "/connect/token":
                OidcSession.Challenge(form["code_verifier"]!).ShouldBe(challenges[form["code"]!]);
                return Json(new JsonObject { ["access_token"] = "admin-token" });
            case "/connect/introspect":
                return secrets.GetValueOrDefault(form["client_id"]!) == form["client_secret"] ? Json(new JsonObject { ["active"] = false }) : new(HttpStatusCode.Unauthorized);
            default:
                return new(HttpStatusCode.NotFound);
        }
    }

    private JsonNode Handle(string method, string path, JsonNode? body)
    {
        switch (method, path.Split('/'))
        {
            case ("GET", ["groups"]): return Page(Groups);
            case ("GET", ["roles"]): return Page(Roles);
            case ("GET", ["applications"]): return Page(Applications);
            case ("GET", ["users"]): return Page(Users);
            case ("GET", ["application-permissions", "applications"]): return Page(Registrations);
            case ("GET", ["applications", "resources"]): return Resources.DeepClone();
            case ("GET", ["application-permissions", "applications", var id]): return Find(Registrations, id).DeepClone();
            case ("GET", ["applications", var id]): return Find(Applications, id).DeepClone();
            case ("GET", ["applications", var id, "resource-grants"]): return grants.GetValueOrDefault(id)?.DeepClone() ?? new JsonArray();
            case ("GET", ["users", var id, "roles"]): return new JsonObject { ["roles"] = Find(Users, id)["roles"]!.DeepClone() };

            case ("POST", ["groups"]): return Add(Groups, body!);
            case ("POST", ["roles"]): return Add(Roles, body!, ("isActive", true));
            case ("POST", ["applications"]): return Add(Applications, body!, ("status", "Active"));
            case ("POST", ["users"]): return Add(Users, body!, ("status", "PendingVerification"), ("roles", new JsonArray()));
            case ("POST", ["applications", "resources"]): return Add(Resources, body!, ("revision", 1));
            case ("POST", ["application-permissions", "applications"]):
                body!["ownerId"]!.GetValue<string>().ShouldBe((string?)Groups.Single()!["id"]);
                return Add(Registrations, body["manifest"]!["application"]!, ("applicationIdentifier", (string?)body["manifest"]!["application"]!["id"]),
                    ("status", "Active"), ("concurrencyToken", 1), ("permissions", new JsonArray([.. body["manifest"]!["permissions"]!.AsArray()
                        .Select(permission => new JsonObject { ["permissionKey"] = (string?)permission!["key"], ["displayName"] = (string?)permission["displayName"] })])));
            case ("POST", ["applications", var id, "credentials", "client-secrets"]):
                string secret = Guid.NewGuid().ToString();
                secrets[(string)Find(Applications, id)["clientId"]!] = secret;
                return new JsonObject { ["clientSecret"] = secret };
            case ("POST", ["users", var id, "roles", var role]):
                Find(Users, id)["roles"]!.AsArray().Add(Find(Roles, role).DeepClone());
                return new JsonObject();
            case ("DELETE", ["users", var id, "roles", var role]):
                JsonArray assigned = Find(Users, id)["roles"]!.AsArray();
                assigned.Remove(Find(assigned, role));
                return new JsonObject();
            case ("PUT", ["applications", var id, "resource-grants", var resource]):
                body!["resourceId"] = resource;
                body["revision"] = 1;
                grants[id] = [body.DeepClone()];
                return body;
            case ("PUT", ["roles", var id]):
                Find(Roles, id)["permissions"] = body!["permissions"]!.DeepClone();
                return new JsonObject();
            default: throw new InvalidOperationException($"Unexpected {method} {path}");
        }
    }

    private static JsonNode Find(JsonArray items, string id) => items.Single(item => (string?)item!["id"] == id)!;

    private static JsonObject Page(JsonArray items) => new() { ["items"] = items.DeepClone(), ["totalCount"] = items.Count };

    private static JsonNode Add(JsonArray items, JsonNode body, params (string Name, JsonNode? Value)[] extra)
    {
        JsonNode item = body.DeepClone();
        item["id"] = Guid.NewGuid().ToString();
        foreach ((string name, JsonNode? value) in extra)
        {
            item[name] = value;
        }
        items.Add(item);
        return item.DeepClone();
    }

    private static HttpResponseMessage Json(JsonNode node) => new(HttpStatusCode.OK) { Content = JsonContent.Create(node) };

    private static HttpResponseMessage RedirectTo(string location) =>
        new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };
}
