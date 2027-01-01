using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Shop.Contracts;
using Shop.Inventory.Service;
using static Shop.Warehouse.Tests.WarehouseFixture;

namespace Shop.Warehouse.Tests;

[Collection(WarehouseCollection.Name)]
public sealed class InventoryTests(WarehouseFixture warehouse)
{
    private const string Mug = "MUG-001";
    private const string Tee = "TEE-002";
    private const string Notebook = "NTB-003";

    private InventoryStore Store => warehouse.Stores[0];

    [Fact]
    public async Task Seeding_again_keeps_the_current_stock()
    {
        StockItem before = await warehouse.StockAsync(Mug);
        await Store.RestockAsync(new RestockItem(Mug, 3), Cancel);

        await Store.SeedAsync(Cancel);

        (await Store.ListAsync(Cancel)).Items.Select(item => item.Sku).ShouldBe(Catalog.Products.Select(product => product.Sku));
        (await warehouse.StockAsync(Mug)).OnHand.ShouldBe(before.OnHand + 3);
    }

    [Fact]
    public async Task Concurrent_reservations_on_two_instances_never_oversell()
    {
        StockItem before = await warehouse.StockAsync(Notebook);
        int available = before.Available;
        string[] orders = [.. Enumerable.Range(0, available + 15).Select(_ => NewOrderId())];

        InventoryResult[] results = await Task.WhenAll(orders.Select((order, index) => Task.Run(() =>
            warehouse.Stores[index % 2].ReserveAsync(new ReserveStock(order, [new StockLine(Notebook, 1)]), Cancel))));

        results.Count(result => result.Success).ShouldBe(available);
        results.Where(result => !result.Success).ShouldAllBe(result => result.Reason!.StartsWith("Insufficient stock"));
        (await warehouse.StockAsync(Notebook)).ShouldBe(before with { Reserved = before.OnHand });

        foreach (string order in orders)
        {
            await Store.ReleaseAsync(new ReleaseStock(order), Cancel);
        }

        (await warehouse.StockAsync(Notebook)).ShouldBe(before);
    }

    [Fact]
    public async Task An_order_is_reserved_completely_or_not_at_all()
    {
        StockItem mug = await warehouse.StockAsync(Mug);
        StockItem tee = await warehouse.StockAsync(Tee);
        string order = NewOrderId();

        InventoryResult result = await Store.ReserveAsync(
            new ReserveStock(order, [new StockLine(Mug, 1), new StockLine(Tee, tee.Available + 1)]), Cancel);

        result.Success.ShouldBeFalse();
        result.Reason!.ShouldContain(tee.Name);
        (await warehouse.StockAsync(Mug)).ShouldBe(mug);
        (await warehouse.StockAsync(Tee)).ShouldBe(tee);

        // The refusal is final for this order, with the same reason, even when stock arrives.
        await Store.RestockAsync(new RestockItem(Tee, 10), Cancel);
        (await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Tee, 1)]), Cancel)).ShouldBe(result);
    }

    [Fact]
    public async Task Repeated_and_simultaneous_requests_for_one_order_count_once()
    {
        StockItem before = await warehouse.StockAsync(Mug);
        string order = NewOrderId();

        InventoryResult[] results = await Task.WhenAll(Enumerable.Range(0, 12).Select(index => Task.Run(() =>
            warehouse.Stores[index % 2].ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 1), new StockLine(Mug, 1)]), Cancel))));
        results.ShouldAllBe(result => result.Success);
        (await warehouse.StockAsync(Mug)).ShouldBe(before with { Reserved = before.Reserved + 2 });

        for (int i = 0; i < 2; i++)
        {
            (await Store.CommitAsync(new CommitStock(order), Cancel)).Success.ShouldBeTrue();
            (await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 2)]), Cancel)).Success.ShouldBeTrue();
        }

        (await warehouse.StockAsync(Mug)).ShouldBe(before with { OnHand = before.OnHand - 2 });
        (await Store.ReleaseAsync(new ReleaseStock(order), Cancel)).Success.ShouldBeFalse();
    }

    [Fact]
    public async Task A_release_is_repeatable_and_refuses_a_later_commit_or_reservation()
    {
        StockItem before = await warehouse.StockAsync(Mug);
        string order = NewOrderId();
        await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 2)]), Cancel);

        (await Store.ReleaseAsync(new ReleaseStock(order), Cancel)).Success.ShouldBeTrue();
        (await Store.ReleaseAsync(new ReleaseStock(order), Cancel)).Success.ShouldBeTrue();

        (await Store.CommitAsync(new CommitStock(order), Cancel)).Success.ShouldBeFalse();
        (await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 2)]), Cancel)).Success.ShouldBeFalse();
        (await warehouse.StockAsync(Mug)).ShouldBe(before);
    }

    [Fact]
    public async Task Of_a_simultaneous_release_and_commit_exactly_one_wins()
    {
        for (int round = 0; round < 20; round++)
        {
            StockItem before = await warehouse.StockAsync(Mug);
            string order = NewOrderId();
            await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 1)]), Cancel);

            Task<InventoryResult> release = Task.Run(() => warehouse.Stores[0].ReleaseAsync(new ReleaseStock(order), Cancel), Cancel);
            Task<InventoryResult> commit = Task.Run(() => warehouse.Stores[1].CommitAsync(new CommitStock(order), Cancel), Cancel);
            await Task.WhenAll(release, commit);

            (await release).Success.ShouldNotBe((await commit).Success);
            (await warehouse.StockAsync(Mug)).ShouldBe(before with { OnHand = before.OnHand - ((await commit).Success ? 1 : 0) });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_crash_before_the_reservation_record_is_repaired_by_the_next_request(bool retryReserve)
    {
        StockItem before = await warehouse.StockAsync(Tee);
        string order = NewOrderId();
        INatsKVStore stock = await BucketAsync(Topology.Buckets.Stock);
        NatsKVEntry<StockEntry> entry = await stock.GetEntryAsync<StockEntry>(Tee, cancellationToken: Cancel);
        await stock.UpdateAsync(Tee, entry.Value!.Hold(order, 2), entry.Revision, cancellationToken: Cancel);

        if (retryReserve)
        {
            (await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Mug, 1), new StockLine(Tee, 2)]), Cancel)).Success.ShouldBeTrue();
            (await warehouse.StockAsync(Tee)).ShouldBe(before with { Reserved = before.Reserved + 2 });
            (await warehouse.ReservationAsync(order))!.Status.ShouldBe(ReservationStatus.Reserved);
        }

        (await Store.ReleaseAsync(new ReleaseStock(order), Cancel)).Success.ShouldBeTrue();
        (await warehouse.StockAsync(Tee)).ShouldBe(before);
    }

    [Fact]
    public async Task A_crash_halfway_a_commit_is_repaired_by_the_next_commit()
    {
        StockItem before = await warehouse.StockAsync(Tee);
        string order = NewOrderId();
        await Store.ReserveAsync(new ReserveStock(order, [new StockLine(Tee, 2)]), Cancel);
        INatsKVStore reservations = await BucketAsync(Topology.Buckets.Reservations);
        await reservations.PutAsync(order, new ReservationEntry(order, [new StockLine(Tee, 2)], ReservationStatus.Committed), cancellationToken: Cancel);

        (await Store.CommitAsync(new CommitStock(order), Cancel)).Success.ShouldBeTrue();

        (await warehouse.StockAsync(Tee)).ShouldBe(before with { OnHand = before.OnHand - 2 });
    }

    [Fact]
    public async Task Bad_input_is_a_service_error_400()
    {
        (await ErrorAsync(Topology.Inventory.Reserve, new ReserveStock(NewOrderId(), [new StockLine("NOPE", 1)]))).ShouldBe(400);
        (await ErrorAsync(Topology.Inventory.Reserve, new ReserveStock(NewOrderId(), [new StockLine(Mug, 0)]))).ShouldBe(400);
        (await ErrorAsync(Topology.Inventory.Reserve, new ReserveStock("not.a>key", [new StockLine(Mug, 1)]))).ShouldBe(400);
        (await ErrorAsync(Topology.Inventory.Reserve, "not json"u8.ToArray())).ShouldBe(400);
        (await ErrorAsync(Topology.Inventory.Commit, Array.Empty<byte>())).ShouldBe(400);
        (await ErrorAsync(Topology.Inventory.Restock, new RestockItem(Mug, 1001))).ShouldBe(400);

        async Task<int> ErrorAsync<T>(string subject, T request) =>
            (await warehouse.Nats.RequestAsync<T, byte[]>(subject, request, cancellationToken: Cancel)).GetServiceStatus().Code;
    }

    [Fact]
    public async Task The_service_is_discoverable_with_described_endpoints_and_stats()
    {
        await warehouse.Nats.RequestAsync<StockList>(Topology.Inventory.List, cancellationToken: Cancel);

        JsonElement info = (await warehouse.Nats.RequestAsync<JsonElement>($"$SRV.INFO.{Topology.Inventory.ServiceName}", cancellationToken: Cancel)).Data;
        JsonElement stats = (await warehouse.Nats.RequestAsync<JsonElement>($"$SRV.STATS.{Topology.Inventory.ServiceName}", cancellationToken: Cancel)).Data;

        info.GetProperty("version").GetString().ShouldBe(Topology.Inventory.ServiceVersion);
        JsonElement[] endpoints = [.. info.GetProperty("endpoints").EnumerateArray()];
        endpoints.Select(endpoint => endpoint.GetProperty("subject").GetString()).ShouldBe(
            [Topology.Inventory.List, Topology.Inventory.Reserve, Topology.Inventory.Release, Topology.Inventory.Commit, Topology.Inventory.Restock],
            ignoreOrder: true);
        endpoints.ShouldAllBe(endpoint => endpoint.GetProperty("queue_group").GetString() == Topology.Inventory.QueueGroup
            && endpoint.GetProperty("metadata").GetProperty("description").GetString() != "");
        stats.GetProperty("endpoints").GetArrayLength().ShouldBe(5);
    }

    private async Task<INatsKVStore> BucketAsync(string name) =>
        await warehouse.Services.GetRequiredService<INatsKVContext>().GetStoreAsync(name, Cancel);
}
