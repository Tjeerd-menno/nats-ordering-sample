using System.Text.Json.Nodes;
using Shop.Contracts;

namespace Shop.Provisioner.Tests;

public sealed class IdentityProvisionerTests : IDisposable
{
    private readonly string password = Guid.NewGuid().ToString();
    private readonly string secretsFile = Path.Combine(Path.GetTempPath(), $"shop-provisioner-{Guid.NewGuid()}.json");
    private readonly FakeIssuer issuer;

    public IdentityProvisionerTests() => issuer = new FakeIssuer(password);

    public void Dispose() => File.Delete(secretsFile);

    [Fact]
    public async Task Second_run_writes_nothing()
    {
        await RunAsync();
        issuer.Users.Count.ShouldBe(DesiredIdentity.Users.Length);
        issuer.Applications.Count.ShouldBe(DesiredIdentity.Clients.Length);
        IdentitySecrets secrets = IdentitySecrets.Load(secretsFile);

        string log = await RunAsync();

        issuer.Writes.ShouldBeEmpty();
        IdentitySecrets.Load(secretsFile).ShouldBe(secrets);
        log.ShouldContain("up to date");
    }

    [Fact]
    public async Task Missing_secrets_file_rotates_every_secret()
    {
        await RunAsync();
        File.Delete(secretsFile);

        string log = await RunAsync();

        issuer.Writes.Count.ShouldBe(3);
        issuer.Writes.ShouldAllBe(write => write.EndsWith("credentials/client-secrets"));
        log.ShouldNotContain(IdentitySecrets.Load(secretsFile).ShopApi);
    }

    [Fact]
    public async Task Only_the_secret_that_stopped_working_is_rotated()
    {
        await RunAsync();
        IdentitySecrets good = IdentitySecrets.Load(secretsFile);
        (good with { Simulator = "stale" }).Save(secretsFile);

        await RunAsync();

        IdentitySecrets current = IdentitySecrets.Load(secretsFile);
        current.ShouldBe(good with { Simulator = current.Simulator });
        current.Simulator.ShouldNotBe("stale");
        issuer.Writes.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Drift_is_put_back()
    {
        await RunAsync();
        JsonNode viewer = issuer.Roles.Single(role => (string?)role!["name"] == Access.Roles.NatsViewer)!;
        viewer["permissions"] = new JsonArray(Access.Permissions.OrderManage);
        issuer.Users.Single(user => (string?)user!["email"] == "carla@shop.example")!["roles"]!.AsArray().Add(viewer.DeepClone());

        string log = await RunAsync();

        issuer.Writes.Count.ShouldBe(2);
        log.ShouldContain($"Updated role {Access.Roles.NatsViewer}");
        log.ShouldContain($"Took role {Access.Roles.NatsViewer} from carla@shop.example");
    }

    private async Task<string> RunAsync()
    {
        issuer.Writes.Clear();
        var log = new StringWriter();
        var options = new IdentityOptions(new Uri("http://issuer/"), secretsFile, "admin@localhost.dev", password, password);
        await new IdentityProvisioner(options, () => issuer, issuer.ActivateAsync, log).RunAsync();
        return log.ToString();
    }
}
