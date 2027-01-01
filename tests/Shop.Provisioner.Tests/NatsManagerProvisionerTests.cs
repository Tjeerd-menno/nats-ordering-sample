using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Shop.Provisioner.Tests;

public sealed class NatsManagerProvisionerTests
{
    private readonly string password = Guid.NewGuid().ToString();
    private readonly FakeNatsManager manager = new();

    [Fact]
    public async Task Environment_is_registered_once()
    {
        manager.WorkingCredential = $"shop:{password}";
        await RunAsync();
        await RunAsync();
        manager.Writes.ShouldBe(["POST /api/environments"]);
    }

    [Fact]
    public async Task Changed_password_updates_the_environment()
    {
        manager.WorkingCredential = $"shop:{password}";
        await RunAsync();
        manager.Environment!["credential"] = "shop:old";

        await RunAsync();

        manager.Writes.Count.ShouldBe(2);
        manager.Writes[1].ShouldStartWith("PUT ");
        ((string?)manager.Environment["credential"]).ShouldBe(manager.WorkingCredential);
    }

    [Fact]
    public async Task Unreachable_server_is_a_failure() => await Should.ThrowAsync<ProvisioningException>(RunAsync);

    private Task RunAsync() => new NatsManagerProvisioner(new NatsManagerOptions(new Uri("http://manager/"), "admin", password,
        "nats://localhost:7430", "shop", password, "http://localhost:7431"), () => manager, TextWriter.Null).RunAsync();

    private sealed class FakeNatsManager : HttpMessageHandler
    {
        private bool signedIn;

        public JsonNode? Environment { get; private set; }
        public string? WorkingCredential { get; set; }
        public List<string> Writes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/alive")
            {
                return new(HttpStatusCode.OK);
            }
            if (path == "/api/auth/login")
            {
                signedIn = true;
                return new(HttpStatusCode.OK);
            }
            signedIn.ShouldBeTrue();
            if (path == "/api/auth/me")
            {
                return new(HttpStatusCode.OK) { Headers = { { "X-XSRF-TOKEN", "xsrf" } } };
            }
            if (request.Method == HttpMethod.Get)
            {
                return Json(path == "/api/environments"
                    ? new JsonObject { ["items"] = Environment is null ? [] : new JsonArray(Environment.DeepClone()), ["totalCount"] = Environment is null ? 0 : 1 }
                    : Environment!.DeepClone());
            }

            request.Headers.GetValues("X-XSRF-TOKEN").ShouldBe(["xsrf"]);
            if (path.EndsWith("/test", StringComparison.Ordinal))
            {
                return Json(new JsonObject { ["reachable"] = (string?)Environment!["credential"] == WorkingCredential });
            }
            Writes.Add($"{request.Method} {path}");
            Environment = (await request.Content!.ReadFromJsonAsync<JsonNode>(cancellationToken))!;
            Environment["id"] = Guid.NewGuid().ToString();
            return Json(Environment.DeepClone());
        }

        private static HttpResponseMessage Json(JsonNode node) => new(HttpStatusCode.OK) { Content = JsonContent.Create(node) };
    }
}
