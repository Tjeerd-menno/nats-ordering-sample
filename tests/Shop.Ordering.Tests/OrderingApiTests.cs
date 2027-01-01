using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.JetStream;
using Shop.Contracts;
using Shop.Ordering.Api;
using static Shop.Contracts.Access;

namespace Shop.Ordering.Tests;

public sealed class OrderingApiTests(OrderingFixture shop) : IClassFixture<OrderingFixture>
{
    private const string Orders = "/api/ordering/orders";
    private static readonly string[] CustomerPermissions = [Permissions.OrderRead, Permissions.OrderCreate, Permissions.OrderCancel];
    private static readonly ShippingAddress Address = new("Carla Customer", "Main 1", "Utrecht", "3500 AA", "Netherlands");

    // A fresh customer per test keeps tests independent on the shared database.
    private readonly string _customerId = Guid.NewGuid().ToString();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private HttpClient Customer => shop.ClientFor(_customerId, CustomerPermissions);

    private HttpClient Manager => shop.ClientFor("maya", [.. CustomerPermissions, Permissions.OrderManage]);

    private INatsJSContext JetStream => shop.Services.GetRequiredService<INatsJSContext>();

    [Fact]
    public async Task Placing_an_order_stores_it_and_announces_it_on_ORDERS()
    {
        using HttpResponseMessage response = await Customer.PostAsJsonAsync(Orders,
            new { lines = new[] { new StockLine("MUG-001", 2), new StockLine("NTB-003", 1) }, shipTo = Address }, Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        Order order = (await response.Content.ReadFromJsonAsync<Order>(Cancel))!;
        response.Headers.Location!.ToString().ShouldBe($"{Orders}/{order.Id}");
        order.CustomerId.ShouldBe(_customerId);
        order.Total.ShouldBe(40.95m);

        OrderPlaced placed = await NextOrderEventAsync<OrderPlaced>(Topology.Subjects.OrderPlaced(order.Id));
        placed.OrderId.ShouldBe(order.Id);
        placed.CustomerId.ShouldBe(_customerId);
        placed.Lines.ShouldBe(order.Lines);
        placed.ShipTo.ShouldBe(Address);
        placed.At.ShouldBe(order.PlacedAt);

        Order stored = await GetAsync(order.Id);
        stored.Lines.ShouldBe(order.Lines);
        stored.ShipTo.ShouldBe(Address);
        (await Customer.GetFromJsonAsync<Order[]>(Orders, Cancel))!.ShouldHaveSingleItem().Id.ShouldBe(order.Id);
    }

    [Fact]
    public async Task Warehouse_progress_moves_the_order_to_shipped_and_never_back()
    {
        Order order = await PlaceAsync();
        DateTimeOffset at = DateTimeOffset.UtcNow;

        await PublishAsync(Topology.Subjects.FulfillmentAccepted(order.Id), new FulfillmentAccepted(order.Id, at));
        await PublishAsync(Topology.Subjects.FulfillmentPacked(order.Id), new FulfillmentPacked(order.Id, "wes", at));
        await PublishAsync(Topology.Subjects.FulfillmentShipped(order.Id), new FulfillmentShipped(order.Id, "PostNL", "3SABC", at));
        Order shipped = await WaitForAsync(order.Id, OrderStatus.Shipped);

        shipped.TrackingNumber.ShouldBe("3SABC");
        shipped.History.Select(entry => entry.Status)
            .ShouldBe([OrderStatus.Placed, OrderStatus.Accepted, OrderStatus.Packed, OrderStatus.Shipped]);

        // A repeat of an earlier step, then another order's step to know when the repeat has been handled.
        await PublishAsync(Topology.Subjects.FulfillmentPacked(order.Id), new FulfillmentPacked(order.Id, "wes", at));
        Order other = await PlaceAsync();
        await PublishAsync(Topology.Subjects.FulfillmentRejected(other.Id), new FulfillmentRejected(other.Id, "Out of stock", at));
        (await WaitForAsync(other.Id, OrderStatus.Rejected)).StatusReason.ShouldBe("Out of stock");
        (await GetAsync(order.Id)).History.Count.ShouldBe(4);
    }

    [Fact]
    public async Task Orders_of_someone_else_do_not_exist_except_for_managers()
    {
        Order order = await PlaceAsync();
        HttpClient stranger = shop.ClientFor("stranger", CustomerPermissions);

        (await stranger.GetAsync($"{Orders}/{order.Id}", Cancel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.GetFromJsonAsync<Order[]>(Orders, Cancel))!.ShouldBeEmpty();

        (await Manager.GetAsync($"{Orders}/{order.Id}", Cancel)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Manager.GetFromJsonAsync<Order[]>(Orders, Cancel))!.ShouldContain(other => other.Id == order.Id);
    }

    [Theory]
    [InlineData("GET", "/api/ordering/catalog", Permissions.OrderCreate)]
    [InlineData("GET", Orders, Permissions.OrderCreate)]
    [InlineData("GET", Orders + "/x", Permissions.OrderCreate)]
    [InlineData("GET", Orders + "/live", Permissions.OrderCreate)]
    [InlineData("POST", Orders, Permissions.OrderRead)]
    [InlineData("POST", Orders + "/x/cancel", Permissions.OrderRead)]
    public async Task Routes_need_a_token_with_their_permission(string method, string path, string otherPermission)
    {
        using HttpClient anonymous = shop.CreateClient();
        await ShouldBeProblemAsync(await SendAsync(anonymous), HttpStatusCode.Unauthorized);

        HttpClient expired = shop.CreateClient();
        expired.DefaultRequestHeaders.Authorization = new("Bearer", OrderingFixture.ExpiredToken);
        await ShouldBeProblemAsync(await SendAsync(expired), HttpStatusCode.Unauthorized);

        await ShouldBeProblemAsync(await SendAsync(shop.ClientFor(_customerId, otherPermission)), HttpStatusCode.Forbidden);

        Task<HttpResponseMessage> SendAsync(HttpClient client) =>
            client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) }, Cancel);
    }

    [Fact]
    public async Task Me_needs_no_permission_and_lists_what_the_caller_may_do()
    {
        JsonElement me = await shop.ClientFor(_customerId).GetFromJsonAsync<JsonElement>("/api/ordering/me", Cancel);
        me.GetProperty("subject").GetString().ShouldBe(_customerId);
        me.GetProperty("permissions").GetArrayLength().ShouldBe(0);

        me = await Customer.GetFromJsonAsync<JsonElement>("/api/ordering/me", Cancel);
        me.GetProperty("permissions").EnumerateArray().Select(key => key.GetString()).ShouldBe(CustomerPermissions);
    }

    [Fact]
    public async Task Invalid_and_malformed_orders_are_400_problems()
    {
        JsonElement problem = await ShouldBeProblemAsync(
            await Customer.PostAsJsonAsync(Orders, new { lines = new[] { new StockLine("NOPE", 0) }, shipTo = Address }, Cancel), HttpStatusCode.BadRequest);
        problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).ShouldBe(["lines[0].sku", "lines[0].quantity"]);

        await ShouldBeProblemAsync(
            await Customer.PostAsync(Orders, new StringContent("{ nope", Encoding.UTF8, "application/json"), Cancel), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cancelling_works_once_and_is_announced()
    {
        Order order = await PlaceAsync();

        using HttpResponseMessage response = await Customer.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<Order>(Cancel))!.Status.ShouldBe(OrderStatus.Cancelled);
        (await NextOrderEventAsync<OrderCancelled>(Topology.Subjects.OrderCancelled(order.Id))).CancelledBy.ShouldBe(_customerId);
        await ShouldBeProblemAsync(await Customer.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Simultaneous_cancels_have_one_winner_and_no_server_error()
    {
        for (int round = 0; round < 5; round++)
        {
            Order order = await PlaceAsync();

            HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 3)
                .Select(_ => Customer.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel)));

            responses.Select(response => response.StatusCode).Order()
                .ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict]);
        }
    }

    [Fact]
    public async Task A_packed_order_cannot_be_cancelled()
    {
        Order order = await PlaceAsync();
        await PublishAsync(Topology.Subjects.FulfillmentPacked(order.Id), new FulfillmentPacked(order.Id, "wes", DateTimeOffset.UtcNow));
        await WaitForAsync(order.Id, OrderStatus.Packed);

        await ShouldBeProblemAsync(await Customer.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel), HttpStatusCode.Conflict);
        (await GetAsync(order.Id)).Status.ShouldBe(OrderStatus.Packed);
    }

    [Fact]
    public async Task Concurrent_changes_to_one_order_are_detected()
    {
        Order order = await PlaceAsync();
        await using AsyncServiceScope first = shop.Services.CreateAsyncScope();
        await using AsyncServiceScope second = shop.Services.CreateAsyncScope();
        OrderingDbContext winner = first.ServiceProvider.GetRequiredService<OrderingDbContext>();
        OrderingDbContext loser = second.ServiceProvider.GetRequiredService<OrderingDbContext>();
        (await winner.Orders.SingleAsync(o => o.Id == order.Id, Cancel)).TryMove(OrderStatus.Accepted, DateTimeOffset.UtcNow).ShouldBeTrue();
        (await loser.Orders.SingleAsync(o => o.Id == order.Id, Cancel)).TryMove(OrderStatus.Cancelled, DateTimeOffset.UtcNow).ShouldBeTrue();

        await winner.SaveChangesAsync(Cancel);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => loser.SaveChangesAsync(Cancel));
    }

    [Fact]
    public async Task Cancelling_while_the_warehouse_accepts_always_succeeds()
    {
        Order[] orders = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PlaceAsync()));

        HttpStatusCode[] answers = await Task.WhenAll(orders.Select(async order =>
        {
            Task accepted = PublishAsync(Topology.Subjects.FulfillmentAccepted(order.Id), new FulfillmentAccepted(order.Id, DateTimeOffset.UtcNow));
            using HttpResponseMessage response = await Customer.PostAsync($"{Orders}/{order.Id}/cancel", null, Cancel);
            await accepted;
            return response.StatusCode;
        }));

        answers.ShouldAllBe(status => status == HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_live_stream_survives_silence_and_carries_only_own_orders()
    {
        using HttpResponseMessage response = await Customer.GetAsync($"{Orders}/live", HttpCompletionOption.ResponseHeadersRead, Cancel);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Cancel));
        using HttpResponseMessage all = await Manager.GetAsync($"{Orders}/live", HttpCompletionOption.ResponseHeadersRead, Cancel);
        using var allReader = new StreamReader(await all.Content.ReadAsStreamAsync(Cancel));
        (await ReadLineAsync(reader)).ShouldBe(": keep-alive");
        (await ReadLineAsync(reader)).ShouldBeEmpty();

        Order foreign = await PlaceAsync(shop.ClientFor("stranger-with-order", CustomerPermissions));
        Order own = await PlaceAsync();

        string line = await ReadLineAsync(reader);
        line.ShouldStartWith("data: {\"id\":");
        line.ShouldContain("\"status\":\"Placed\"");
        JsonSerializer.Deserialize<Order>(line["data: ".Length..], JsonSerializerOptions.Web)!.Id.ShouldBe(own.Id);

        do
        {
            line = await ReadLineAsync(allReader);
        }
        while (!line.Contains(foreign.Id, StringComparison.Ordinal));

        static async Task<string> ReadLineAsync(StreamReader reader) =>
            (await reader.ReadLineAsync(Cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Cancel)).ShouldNotBeNull();
    }

    private Task<Order> PlaceAsync() => PlaceAsync(Customer);

    private static async Task<Order> PlaceAsync(HttpClient client)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(Orders,
            new { lines = new[] { new StockLine("MUG-001", 1) }, shipTo = Address }, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Order>(Cancel))!;
    }

    private async Task<Order> GetAsync(string id) => (await Customer.GetFromJsonAsync<Order>($"{Orders}/{id}", Cancel))!;

    private async Task<Order> WaitForAsync(string id, OrderStatus status)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            Order order = await GetAsync(id);
            if (order.Status == status)
            {
                return order;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    /// <summary>Publishes like fulfillment does: typed, through the NATS client's own serializer.</summary>
    private async Task PublishAsync<TEvent>(string subject, TEvent payload) =>
        (await JetStream.PublishAsync(subject, payload, cancellationToken: Cancel)).EnsureSuccess();

    /// <summary>Reads like fulfillment does, which proves that the outbox JSON suits the client's serializer.</summary>
    private async Task<TEvent> NextOrderEventAsync<TEvent>(string subject) where TEvent : class
    {
        INatsJSConsumer consumer = await JetStream.CreateOrderedConsumerAsync(Topology.Streams.Orders,
            new NatsJSOrderedConsumerOpts { FilterSubjects = [subject] }, Cancel);
        INatsJSMsg<TEvent>? message = await consumer.NextAsync<TEvent>(
            opts: new NatsJSNextOpts { Expires = TimeSpan.FromSeconds(10) }, cancellationToken: Cancel);
        message.ShouldNotBeNull().EnsureSuccess();
        return message.Data.ShouldNotBeNull();
    }

    private static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }
}
