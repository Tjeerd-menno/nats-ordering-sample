using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.JetStream;
using Shop.Contracts;
using Shop.Fulfillment.Api;
using Shop.Persistence;
using static Shop.Contracts.Access;
using static Shop.Warehouse.Tests.WarehouseFixture;

namespace Shop.Warehouse.Tests;

[Collection(WarehouseCollection.Name)]
public sealed class FulfillmentTests(WarehouseFixture warehouse)
{
    private const string Bag = "BAG-004";
    private const string Keyboard = "KBD-006";

    [Fact]
    public async Task A_placed_order_becomes_a_task_with_reserved_stock_and_is_accepted()
    {
        StockItem before = await warehouse.StockAsync(Bag);

        string order = await warehouse.PlaceAsync(new StockLine(Bag, 2));

        FulfillmentTask task = await warehouse.WaitForTaskAsync(order, FulfillmentStatus.ReadyToPack);
        task.Lines.ShouldBe([new OrderLine(Bag, "Canvas backpack", 2, 10.50m)]);
        task.ShipTo.City.ShouldBe("Utrecht");
        (await warehouse.WaitForEventAsync<FulfillmentAccepted>(Topology.Subjects.FulfillmentAccepted(order))).OrderId.ShouldBe(order);
        (await warehouse.StockAsync(Bag)).ShouldBe(before with { Reserved = before.Reserved + 2 });
    }

    [Fact]
    public async Task An_event_delivered_twice_is_applied_once()
    {
        StockItem before = await warehouse.StockAsync(Bag);
        OrderPlaced placed = Placed(NewOrderId(), new StockLine(Bag, 1));
        await warehouse.PublishAsync(Topology.Subjects.OrderPlaced(placed.OrderId), placed);
        await warehouse.PublishAsync(Topology.Subjects.OrderPlaced(placed.OrderId), placed);
        await warehouse.WaitForTaskAsync(await warehouse.PlaceAsync(new StockLine(Bag, 1)), FulfillmentStatus.ReadyToPack); // Handled after both.

        await using AsyncServiceScope scope = warehouse.Services.CreateAsyncScope();
        FulfillmentDbContext db = scope.ServiceProvider.GetRequiredService<FulfillmentDbContext>();
        (await db.Set<OutboxMessage>().CountAsync(message => message.Subject.EndsWith(placed.OrderId), Cancel)).ShouldBe(1);
        (await warehouse.StockAsync(Bag)).Reserved.ShouldBe(before.Reserved + 2);
    }

    [Fact]
    public async Task An_order_without_enough_stock_is_rejected_with_the_reason()
    {
        StockItem before = await warehouse.StockAsync(Keyboard);

        string order = await warehouse.PlaceAsync(new StockLine(Bag, 1), new StockLine(Keyboard, before.Available + 1));

        string reason = (await warehouse.WaitForTaskAsync(order, FulfillmentStatus.Rejected)).Reason!;
        reason.ShouldContain("Mechanical keyboard");
        (await warehouse.WaitForEventAsync<FulfillmentRejected>(Topology.Subjects.FulfillmentRejected(order))).Reason.ShouldBe(reason);
        (await warehouse.StockAsync(Keyboard)).ShouldBe(before);
    }

    [Fact]
    public async Task An_order_for_an_unknown_product_is_rejected_instead_of_retried() =>
        (await warehouse.WaitForTaskAsync(await warehouse.PlaceAsync(new StockLine("NOPE", 1)), FulfillmentStatus.Rejected)).Reason.ShouldNotBeNull();

    [Fact]
    public async Task An_unreadable_event_does_not_block_the_next_one()
    {
        await warehouse.PublishAsync(Topology.Subjects.OrderPlaced("broken"), "not json"u8.ToArray());

        await warehouse.WaitForTaskAsync(await warehouse.PlaceAsync(new StockLine(Bag, 1)), FulfillmentStatus.ReadyToPack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_closes_the_task_and_releases_the_stock(bool packed)
    {
        StockItem before = await warehouse.StockAsync(Bag);
        string order = await ReadyAsync(Bag, 2);
        if (packed)
        {
            (await PostAsync(order, "pack")).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await warehouse.CancelAsync(order);

        await warehouse.WaitForTaskAsync(order, FulfillmentStatus.Cancelled);
        (await warehouse.StockAsync(Bag)).ShouldBe(before);
        (await PostAsync(order, "pack")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await PostAsync(order, "ship", new { carrier = "PostNL" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_cancellation_that_overtakes_its_order_leaves_no_open_task_or_reserved_stock()
    {
        StockItem before = await warehouse.StockAsync(Bag);
        string order = NewOrderId();
        await warehouse.CancelAsync(order);
        await EventuallyAsync(() => warehouse.ReservationAsync(order), "the early release");

        await warehouse.PublishAsync(Topology.Subjects.OrderPlaced(order), Placed(order, new StockLine(Bag, 1)));

        await warehouse.WaitForTaskAsync(order, FulfillmentStatus.Rejected);
        (await warehouse.StockAsync(Bag)).ShouldBe(before);
    }

    [Fact]
    public async Task Packing_stores_the_slip_and_announces_who_packed()
    {
        string order = await ReadyAsync(Bag, 1);
        using HttpClient client = warehouse.Warehouse();
        (await client.GetAsync($"/api/fulfillment/tasks/{order}/packing-slip", Cancel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        HttpResponseMessage response = await PostAsync(order, "pack");

        JsonElement task = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        task.GetProperty("status").GetString().ShouldBe("Packed");
        task.GetProperty("handledBy").GetString().ShouldBe("wes");
        HttpResponseMessage slip = await client.GetAsync($"/api/fulfillment/tasks/{order}/packing-slip", Cancel);
        slip.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
        string text = await slip.Content.ReadAsStringAsync(Cancel);
        text.ShouldContain(order);
        text.ShouldContain("Canvas backpack");
        text.ShouldContain("3511 AA Utrecht");
        (await warehouse.WaitForEventAsync<FulfillmentPacked>(Topology.Subjects.FulfillmentPacked(order))).HandledBy.ShouldBe("wes");
        (await PostAsync(order, "pack")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Shipping_lowers_the_on_hand_stock_and_announces_the_tracking_number()
    {
        StockItem before = await warehouse.StockAsync(Bag);
        string order = await ReadyAsync(Bag, 2);
        (await PostAsync(order, "ship", new { carrier = "PostNL" })).StatusCode.ShouldBe(HttpStatusCode.Conflict); // Not packed yet.
        await PostAsync(order, "pack");

        HttpResponseMessage response = await PostAsync(order, "ship", new { carrier = " PostNL " });

        FulfillmentTask task = (await response.Content.ReadFromJsonAsync<FulfillmentTask>(Cancel))!;
        task.Status.ShouldBe(FulfillmentStatus.Shipped);
        FulfillmentShipped shipped = await warehouse.WaitForEventAsync<FulfillmentShipped>(Topology.Subjects.FulfillmentShipped(order));
        shipped.Carrier.ShouldBe("PostNL");
        shipped.TrackingNumber.ShouldBe(task.TrackingNumber);
        (await warehouse.StockAsync(Bag)).ShouldBe(before with { OnHand = before.OnHand - 2 });
        (await PostAsync(order, "ship", new { carrier = "PostNL" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Of_simultaneous_shipping_and_cancelling_exactly_one_wins()
    {
        for (int round = 0; round < 10; round++)
        {
            StockItem before = await warehouse.StockAsync(Bag);
            string order = await ReadyAsync(Bag, 1);
            await PostAsync(order, "pack");

            Task<HttpResponseMessage> ship = PostAsync(order, "ship", new { carrier = "PostNL" });
            await warehouse.CancelAsync(order);
            bool shipped = (await ship).StatusCode == HttpStatusCode.OK;

            FulfillmentTask task = await warehouse.WaitForTaskAsync(order, shipped ? FulfillmentStatus.Shipped : FulfillmentStatus.Cancelled);
            await DrainedAsync();
            (await warehouse.TaskAsync(order))!.Status.ShouldBe(task.Status);
            (await warehouse.ReservationAsync(order))!.Status.ShouldBe(shipped ? ReservationStatus.Committed : ReservationStatus.Released);
            (await warehouse.StockAsync(Bag)).ShouldBe(before with { OnHand = before.OnHand - (shipped ? 1 : 0) });
        }
    }

    [Fact]
    public async Task Shipping_is_refused_once_a_cancellation_released_the_stock_but_did_not_close_the_task_yet()
    {
        string order = await ReadyAsync(Bag, 1);
        await PostAsync(order, "pack");
        await warehouse.Stores[0].ReleaseAsync(new ReleaseStock(order), Cancel);

        (await PostAsync(order, "ship", new { carrier = "PostNL" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await warehouse.TaskAsync(order))!.Status.ShouldBe(FulfillmentStatus.Packed);

        await warehouse.CancelAsync(order);
        await warehouse.WaitForTaskAsync(order, FulfillmentStatus.Cancelled);
    }

    [Fact]
    public async Task Cancelling_is_refused_once_shipping_took_the_stock_and_shipping_can_be_repeated_after_a_crash()
    {
        StockItem before = await warehouse.StockAsync(Bag);
        string order = await ReadyAsync(Bag, 1);
        await PostAsync(order, "pack");
        await warehouse.Stores[0].CommitAsync(new CommitStock(order), Cancel);

        await warehouse.CancelAsync(order);
        await DrainedAsync();
        (await warehouse.TaskAsync(order))!.Status.ShouldBe(FulfillmentStatus.Packed);

        (await PostAsync(order, "ship", new { carrier = "PostNL" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await warehouse.StockAsync(Bag)).ShouldBe(before with { OnHand = before.OnHand - 1 });
    }

    [Fact]
    public async Task Of_simultaneous_shippers_one_wins_and_one_tracking_number_is_announced()
    {
        string order = await ReadyAsync(Bag, 1);
        await PostAsync(order, "pack");

        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostAsync(order, "ship", new { carrier = "PostNL" })));

        HttpResponseMessage winner = responses.Single(response => response.StatusCode == HttpStatusCode.OK);
        responses.Count(response => response.StatusCode == HttpStatusCode.Conflict).ShouldBe(3);
        (await warehouse.WaitForEventAsync<FulfillmentShipped>(Topology.Subjects.FulfillmentShipped(order))).TrackingNumber
            .ShouldBe((await winner.Content.ReadFromJsonAsync<FulfillmentTask>(Cancel))!.TrackingNumber);
    }

    [Fact]
    public async Task Open_tasks_are_listed_oldest_first_before_closed_ones()
    {
        string closed = await ReadyAsync(Bag, 1);
        await warehouse.CancelAsync(closed);
        await warehouse.WaitForTaskAsync(closed, FulfillmentStatus.Cancelled);
        string first = await ReadyAsync(Bag, 1);
        string second = await ReadyAsync(Bag, 1);

        using HttpClient client = warehouse.Warehouse();
        List<string> ids = [.. (await client.GetFromJsonAsync<FulfillmentTask[]>("/api/fulfillment/tasks", Cancel))!.Select(task => task.OrderId)];

        ids.IndexOf(first).ShouldBeLessThan(ids.IndexOf(second));
        ids.IndexOf(second).ShouldBeLessThan(ids.IndexOf(closed));
    }

    [Fact]
    public async Task Stock_is_listed_and_restocked_through_the_inventory_service()
    {
        using HttpClient client = warehouse.Warehouse();
        StockItem before = (await client.GetFromJsonAsync<StockItem[]>("/api/fulfillment/stock", Cancel))!.Single(item => item.Sku == Keyboard);

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/fulfillment/stock/{Keyboard}/restock", new { quantity = 2 }, Cancel);

        JsonElement[] stock = (await response.Content.ReadFromJsonAsync<JsonElement[]>(Cancel))!;
        stock.Length.ShouldBe(Catalog.Products.Count);
        JsonElement keyboard = stock.Single(item => item.GetProperty("sku").GetString() == Keyboard);
        keyboard.GetProperty("onHand").GetInt32().ShouldBe(before.OnHand + 2);
        keyboard.GetProperty("available").GetInt32().ShouldBe(before.Available + 2);
    }

    [Fact]
    public async Task Invalid_requests_get_problem_details()
    {
        using HttpClient client = warehouse.Warehouse();
        string order = await ReadyAsync(Bag, 1);

        await ShouldBeInvalidAsync(await PostAsync(order, "ship", new { carrier = " " }), "carrier");
        await ShouldBeInvalidAsync(await client.PostAsJsonAsync($"/api/fulfillment/stock/{Bag}/restock", new { quantity = 0 }, Cancel), "quantity");
        await ShouldBeInvalidAsync(await client.PostAsJsonAsync($"/api/fulfillment/stock/{Bag}/restock", new { quantity = 1001 }, Cancel), "quantity");
        HttpResponseMessage malformed = await client.PostAsync($"/api/fulfillment/tasks/{order}/ship",
            new StringContent("{", System.Text.Encoding.UTF8, "application/json"), Cancel);
        malformed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        malformed.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        (await PostAsync("unknown", "pack")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        HttpResponseMessage missing = await PostAsync("unknown", "ship", new { carrier = "PostNL" });
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        (await client.PostAsJsonAsync("/api/fulfillment/stock/NOPE/restock", new { quantity = 1 }, Cancel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        static async Task ShouldBeInvalidAsync(HttpResponseMessage response, string field)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData("GET", "tasks", Permissions.FulfillmentRead)]
    [InlineData("POST", "tasks/unknown/pack", Permissions.FulfillmentProcess)]
    [InlineData("POST", "tasks/unknown/ship", Permissions.FulfillmentProcess)]
    [InlineData("GET", "tasks/unknown/packing-slip", Permissions.FulfillmentRead)]
    [InlineData("GET", "stock", Permissions.InventoryRead)]
    [InlineData("POST", "stock/NOPE/restock", Permissions.InventoryRestock)]
    public async Task Every_route_needs_a_valid_token_with_its_own_permission(string method, string route, string permission)
    {
        string[] others = [.. new[] { Permissions.FulfillmentRead, Permissions.FulfillmentProcess, Permissions.InventoryRead,
            Permissions.InventoryRestock, Permissions.OrderManage }.Where(other => other != permission)];

        HttpResponseMessage anonymous = await SendAsync(warehouse.Anonymous());
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        anonymous.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        (await SendAsync(warehouse.Client("revoked", permission))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await SendAsync(warehouse.Client("maya", others))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(warehouse.Client("maya", permission))).StatusCode
            .ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.NotFound);

        async Task<HttpResponseMessage> SendAsync(HttpClient client)
        {
            using (client)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/fulfillment/{route}");
                request.Content = method == "POST" ? JsonContent.Create(new { carrier = "PostNL", quantity = 1 }) : null;
                return await client.SendAsync(request, Cancel);
            }
        }
    }

    [Fact]
    public async Task Work_waits_for_an_inventory_outage_to_end()
    {
        string order;
        await warehouse.StopInventoryAsync();
        try
        {
            order = await warehouse.PlaceAsync(new StockLine(Bag, 1));
            using HttpClient client = warehouse.Warehouse();
            HttpResponseMessage response = await client.GetAsync("/api/fulfillment/stock", Cancel);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
            (await warehouse.TaskAsync(order)).ShouldBeNull();
        }
        finally
        {
            await warehouse.StartInventoryAsync();
        }

        await warehouse.WaitForTaskAsync(order, FulfillmentStatus.ReadyToPack);
    }

    private async Task<string> ReadyAsync(string sku, int quantity)
    {
        string order = await warehouse.PlaceAsync(new StockLine(sku, quantity));
        await warehouse.WaitForTaskAsync(order, FulfillmentStatus.ReadyToPack);
        return order;
    }

    private async Task<HttpResponseMessage> PostAsync(string order, string action, object? body = null)
    {
        using HttpClient client = warehouse.Warehouse();
        return await client.PostAsJsonAsync($"/api/fulfillment/tasks/{order}/{action}", body, Cancel);
    }

    /// <summary>Waits until the consumer has acknowledged every order event.</summary>
    private Task<object> DrainedAsync() => EventuallyAsync(async () =>
    {
        INatsJSConsumer consumer = await warehouse.JetStream.GetConsumerAsync(Topology.Streams.Orders, Topology.Consumers.FulfillmentOrders, Cancel);
        return consumer.Info is { NumPending: 0, NumAckPending: 0 } ? new object() : null;
    }, "the consumer to finish");
}
