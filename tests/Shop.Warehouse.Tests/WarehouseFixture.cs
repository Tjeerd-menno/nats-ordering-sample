using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;
using Shop.Contracts;
using Shop.Fulfillment.Api;
using Shop.Inventory.Service;
using Shop.ServiceDefaults;
using Testcontainers.Nats;
using Testcontainers.PostgreSql;
using static Shop.Contracts.Access;

namespace Shop.Warehouse.Tests;

/// <summary>Everything that needs the containers shares them and runs one test at a time, because the stock is shared too.</summary>
[CollectionDefinition(Name)]
public sealed class WarehouseCollection : ICollectionFixture<WarehouseFixture>
{
    public const string Name = "warehouse";
}

/// <summary>PostgreSQL, NATS, two inventory instances and the fulfillment API with a stubbed introspection endpoint.</summary>
public sealed class WarehouseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.6").Build();
    private readonly NatsContainer _nats = new NatsBuilder("nats:2.15").Build(); // Testcontainers starts it with JetStream.
    private readonly string _secretsFile = Path.Combine(Path.GetTempPath(), $"shop-warehouse-tests-{Guid.NewGuid():N}.json");
    private readonly List<IHost> _inventory = [];
    private WebApplicationFactory<FulfillmentDbContext> _api = null!;

    internal IServiceProvider Services => _api.Services;
    internal INatsConnection Nats => Services.GetRequiredService<INatsConnection>();
    internal INatsJSContext JetStream => Services.GetRequiredService<INatsJSContext>();

    /// <summary>One store per inventory instance, each with its own NATS connection.</summary>
    internal InventoryStore[] Stores => [.. _inventory.Select(host => host.Services.GetRequiredService<InventoryStore>())];

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _nats.StartAsync());
        new IdentitySecrets("test-secret", "unused", "unused").Save(_secretsFile);
        await StartInventoryAsync();
        _api = new WebApplicationFactory<FulfillmentDbContext>().WithWebHostBuilder(host => host
            .UseSetting("Nats:Url", _nats.GetConnectionString())
            .UseSetting("Logging:LogLevel:Default", "Error")
            .UseSetting("ConnectionStrings:fulfillment", _postgres.GetConnectionString())
            .UseSetting("Identity:SecretsFile", _secretsFile)
            .ConfigureTestServices(services => services.AddHttpClient<IntrospectionClient>()
                .ConfigurePrimaryHttpMessageHandler(() => new IntrospectionStub())));
        _ = _api.Server;
    }

    public async ValueTask DisposeAsync()
    {
        await _api.DisposeAsync();
        await StopInventoryAsync();
        await _nats.DisposeAsync();
        await _postgres.DisposeAsync();
        File.Delete(_secretsFile);
    }

    internal async Task StartInventoryAsync()
    {
        for (int instance = 0; instance < 2; instance++)
        {
            HostApplicationBuilder builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection([new("Nats:Url", _nats.GetConnectionString()), new("Logging:LogLevel:Default", "Error")]);
            builder.AddInventory();
            IHost host = builder.Build();
            await host.StartAsync();
            _inventory.Add(host);
        }
    }

    internal async Task StopInventoryAsync()
    {
        foreach (IHost host in _inventory)
        {
            await host.StopAsync();
            await ((IAsyncDisposable)host).DisposeAsync();
        }

        _inventory.Clear();
    }

    /// <summary>A client whose token the stub resolves to this subject and these permissions.</summary>
    internal HttpClient Client(string subject, params string[] permissions)
    {
        HttpClient client = _api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", $"{subject}~{string.Join('~', permissions)}");
        return client;
    }

    internal HttpClient Anonymous() => _api.CreateClient();

    internal HttpClient Warehouse() =>
        Client("wes", Permissions.FulfillmentRead, Permissions.FulfillmentProcess, Permissions.InventoryRead, Permissions.InventoryRestock);

    internal async Task<StockItem> StockAsync(string sku) =>
        (await Stores[0].ListAsync(Cancel)).Items.Single(item => item.Sku == sku);

    internal async Task<Reservation?> ReservationAsync(string orderId)
    {
        INatsKVStore store = await Services.GetRequiredService<INatsKVContext>().GetStoreAsync(Topology.Buckets.Reservations, Cancel);
        NatsResult<NatsKVEntry<Reservation>> entry = await store.TryGetEntryAsync<Reservation>(orderId, cancellationToken: Cancel);
        return entry.Success ? entry.Value.Value : null;
    }

    /// <summary>Publishes like ordering's outbox would be read: with the NATS client's own typed JSON serializer.</summary>
    internal async Task PublishAsync<T>(string subject, T message) =>
        (await JetStream.PublishAsync(subject, message, cancellationToken: Cancel)).EnsureSuccess();

    internal async Task<string> PlaceAsync(params StockLine[] lines)
    {
        string orderId = NewOrderId();
        await PublishAsync(Topology.Subjects.OrderPlaced(orderId), Placed(orderId, lines));
        return orderId;
    }

    internal Task CancelAsync(string orderId) =>
        PublishAsync(Topology.Subjects.OrderCancelled(orderId), new OrderCancelled(orderId, "carla", DateTimeOffset.UtcNow));

    internal static OrderPlaced Placed(string orderId, params StockLine[] lines) => new(orderId, "carla",
        [.. lines.Select(line => new OrderLine(line.Sku, Catalog.Find(line.Sku)?.Name ?? "Unknown", line.Quantity, 10.50m))],
        new ShippingAddress("Carla Customer", "Main Street 1", "Utrecht", "3511 AA", "NL"), DateTimeOffset.UtcNow);

    internal async Task<FulfillmentTask?> TaskAsync(string orderId)
    {
        using HttpClient client = Warehouse();
        return (await client.GetFromJsonAsync<FulfillmentTask[]>("/api/fulfillment/tasks", Cancel))!.SingleOrDefault(task => task.OrderId == orderId);
    }

    internal Task<FulfillmentTask> WaitForTaskAsync(string orderId, FulfillmentStatus status) =>
        EventuallyAsync(async () => await TaskAsync(orderId) is { } task && task.Status == status ? task : null, $"task {orderId} to be {status}");

    internal Task<T> WaitForEventAsync<T>(string subject) where T : class => EventuallyAsync(async () =>
    {
        try
        {
            INatsJSStream stream = await JetStream.GetStreamAsync(Topology.Streams.Fulfillment, cancellationToken: Cancel);
            StreamMsgGetResponse response = await stream.GetAsync(new StreamMsgGetRequest { LastBySubj = subject }, Cancel);
            return System.Text.Json.JsonSerializer.Deserialize<T>(response.Message.Data.Span);
        }
        catch (NatsJSApiException exception) when (exception.Error.Code == 404)
        {
            return null;
        }
    }, $"an event on {subject}");

    internal static async Task<T> EventuallyAsync<T>(Func<Task<T?>> probe, string what) where T : class
    {
        for (DateTime deadline = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < deadline; await Task.Delay(100, Cancel))
        {
            if (await probe() is { } result)
            {
                return result;
            }
        }

        throw new TimeoutException($"Waited 30 s for {what}.");
    }

    internal static string NewOrderId() => Guid.NewGuid().ToString("N");

    internal static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Answers like OpenIdentityStack for tokens of the form "subject~permission~permission".</summary>
    private sealed class IntrospectionStub : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            bool authentic = form["client_id"] == Access.Audience && form["client_secret"] == "test-secret";
            string[] token = form["token"].ToString().Split('~', StringSplitOptions.RemoveEmptyEntries);
            return !authentic
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = token[0] == "revoked"
                        ? JsonContent.Create(new { active = false })
                        : JsonContent.Create(new { active = true, sub = token[0], aud = Access.Audience, permissions = token[1..] }),
                };
        }
    }
}
