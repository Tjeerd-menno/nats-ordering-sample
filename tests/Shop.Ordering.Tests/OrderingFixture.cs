using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Shop.Contracts;
using Shop.Ordering.Api;
using Shop.ServiceDefaults;
using Testcontainers.Nats;
using Testcontainers.PostgreSql;

namespace Shop.Ordering.Tests;

/// <summary>The real API on real PostgreSQL and NATS. Only the issuer's introspection endpoint is stubbed.</summary>
public sealed class OrderingFixture : WebApplicationFactory<OrderingDbContext>, IAsyncLifetime
{
    public const string ExpiredToken = "expired";
    private const string NatsUser = "shop";
    private const string NatsPassword = "test-password";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.6").Build();
    private readonly NatsContainer _nats = new NatsBuilder("nats:2.15").WithUsername(NatsUser).WithPassword(NatsPassword).Build();
    private readonly string _secretsFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");

    public async ValueTask InitializeAsync()
    {
        new IdentitySecrets("api-secret", "simulator", "manager").Save(_secretsFile);
        await Task.WhenAll(_postgres.StartAsync(), _nats.StartAsync());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _nats.DisposeAsync();
        File.Delete(_secretsFile);
    }

    /// <summary>A client for the given user. The bearer token is the encoded introspection answer.</summary>
    public HttpClient ClientFor(string subject, params string[] permissions)
    {
        HttpClient client = CreateClient();
        string token = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(
            new { active = true, sub = subject, aud = Access.Audience, permissions }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:ordering", _postgres.GetConnectionString());
        builder.UseSetting("Nats:Url", $"nats://{_nats.Hostname}:{_nats.GetMappedPublicPort(NatsBuilder.NatsClientPort)}");
        builder.UseSetting("Nats:Username", NatsUser);
        builder.UseSetting("Nats:Password", NatsPassword);
        builder.UseSetting("Identity:SecretsFile", _secretsFile);
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureTestServices(services => services.AddHttpClient<IntrospectionClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(IntrospectAsync)));
    }

    private static async Task<HttpResponseMessage> IntrospectAsync(HttpRequestMessage request)
    {
        request.RequestUri!.AbsolutePath.ShouldBe("/connect/introspect");
        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync());
        form["client_secret"].ToString().ShouldBe("api-secret");
        string token = form["token"].ToString();
        string answer = token == ExpiredToken ? """{"active":false}""" : Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
    }
}
