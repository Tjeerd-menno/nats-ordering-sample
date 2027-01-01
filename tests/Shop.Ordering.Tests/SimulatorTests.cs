using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shop.Contracts;
using Shop.Ordering.Api;
using Shop.Simulator;

namespace Shop.Ordering.Tests;

public sealed class SimulatorTests : IDisposable
{
    private readonly string _secretsFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly IHttpClientFactory _clients = Substitute.For<IHttpClientFactory>();
    private readonly IConfiguration _configuration;
    private readonly List<string> _tokenRequests = [];
    private readonly List<PlaceOrderRequest> _orders = [];
    private readonly List<string?> _bearers = [];
    private readonly List<string> _cancelled = [];
    private Order[] _existing = [];
    private HttpStatusCode _cancelAnswer = HttpStatusCode.OK;
    private HttpStatusCode _orderingAnswer = HttpStatusCode.Created;
    private DateTimeOffset _now = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);

    public SimulatorTests()
    {
        new IdentitySecrets("api", "simulator-secret", "manager").Save(_secretsFile);
        _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:SecretsFile"] = _secretsFile }).Build();
        _clock.GetUtcNow().Returns(_ => _now);
        Serve(TokenSource.HttpClientName, async request =>
        {
            request.RequestUri!.AbsolutePath.ShouldBe("/connect/token");
            _tokenRequests.Add(await request.Content!.ReadAsStringAsync());
            return Json(HttpStatusCode.OK, new { access_token = $"token-{_tokenRequests.Count}", expires_in = 300 });
        });
        Serve(OrderSimulator.HttpClientName, async request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/cancel", StringComparison.Ordinal))
            {
                _cancelled.Add(path);
                return Json(_cancelAnswer, new { });
            }

            path.ShouldBe("/api/ordering/orders");
            if (request.Method == HttpMethod.Get)
            {
                return Json(HttpStatusCode.OK, _existing);
            }

            _bearers.Add(request.Headers.Authorization?.ToString());
            PlaceOrderRequest order = (await request.Content!.ReadFromJsonAsync<PlaceOrderRequest>())!;
            _orders.Add(order);
            return Json(_orderingAnswer, OrderEntity.Place("shop-simulator", order.Lines!.OfType<StockLine>(), order.ShipTo!, _now).ToContract());
        });
    }

    public void Dispose() => File.Delete(_secretsFile);

    [Fact]
    public async Task The_token_is_reused_until_shortly_before_it_expires()
    {
        var tokens = new TokenSource(_clients, _configuration, _clock);

        (await tokens.GetAsync(TestContext.Current.CancellationToken)).ShouldBe("token-1");
        _now += TimeSpan.FromSeconds(269);
        (await tokens.GetAsync(TestContext.Current.CancellationToken)).ShouldBe("token-1");
        _now += TimeSpan.FromSeconds(1);
        (await tokens.GetAsync(TestContext.Current.CancellationToken)).ShouldBe("token-2");

        _tokenRequests[0].ShouldBe("grant_type=client_credentials&client_id=shop-simulator&client_secret=simulator-secret&scope=shop.api");
    }

    [Fact]
    public async Task Random_orders_always_pass_the_api_validation()
    {
        OrderSimulator simulator = Simulator();
        for (int i = 0; i < 50; i++)
        {
            await simulator.PlaceOrderAsync(TestContext.Current.CancellationToken);
        }

        _orders.Count.ShouldBe(50);
        _orders.ShouldAllBe(order => order.Validate().Count == 0);
        _orders.SelectMany(order => order.Lines!).ShouldAllBe(line => line!.Sku != "KBD-006");
        _bearers.ShouldAllBe(bearer => bearer == "Bearer token-1");
    }

    [Fact]
    public async Task A_refused_token_is_replaced_on_the_next_order()
    {
        OrderSimulator simulator = Simulator();
        _orderingAnswer = HttpStatusCode.Unauthorized;
        await Should.ThrowAsync<HttpRequestException>(() => simulator.PlaceOrderAsync(TestContext.Current.CancellationToken));

        _orderingAnswer = HttpStatusCode.Created;
        await simulator.PlaceOrderAsync(TestContext.Current.CancellationToken);

        _bearers.ShouldBe(["Bearer token-1", "Bearer token-2"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task Only_accepted_orders_older_than_the_limit_are_cancelled(HttpStatusCode answer)
    {
        _cancelAnswer = answer;
        _existing =
        [
            Existing("fresh", OrderStatus.Accepted, minutesAgo: 4),
            Existing("stale-1", OrderStatus.Accepted, minutesAgo: 6),
            Existing("packed", OrderStatus.Packed, minutesAgo: 6),
            Existing("cancelled", OrderStatus.Cancelled, minutesAgo: 6),
            Existing("stale-2", OrderStatus.Accepted, minutesAgo: 600),
        ];

        await Simulator().CancelStaleOrdersAsync(TestContext.Current.CancellationToken);

        _cancelled.ShouldBe(["/api/ordering/orders/stale-1/cancel", "/api/ordering/orders/stale-2/cancel"]);
    }

    private Order Existing(string id, OrderStatus status, int minutesAgo) =>
        new(id, "shop-simulator", [], new("N", "S", "C", "P", "L"), 1, status, _now.AddMinutes(-minutesAgo), _now, null, null, []);

    private OrderSimulator Simulator() =>
        new(_clients, new TokenSource(_clients, _configuration, _clock), _configuration, _clock, NullLogger<OrderSimulator>.Instance);

    private void Serve(string client, Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) =>
        _clients.CreateClient(client).Returns(_ => new HttpClient(new StubHandler(respond)) { BaseAddress = new Uri("http://localhost/") });

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status) { Content = JsonContent.Create(body) };
}
