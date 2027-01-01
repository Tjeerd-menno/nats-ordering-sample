using System.Text.RegularExpressions;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;
using NATS.Client.Services;
using Shop.Contracts;

namespace Shop.Inventory.Service;

/// <summary>
/// Stored form of <see cref="StockItem"/>, readable as one. <paramref name="Holds"/> (order id to quantity)
/// says which orders are already counted in Reserved, so applying or settling an order twice changes nothing.
/// </summary>
internal sealed record StockEntry(string Sku, string Name, int OnHand, IReadOnlyDictionary<string, int> Holds)
{
    public int Reserved => Holds.Values.Sum();
    public int Available => OnHand - Reserved;

    public StockEntry Hold(string orderId, int quantity) => this with { Holds = new Dictionary<string, int>(Holds) { [orderId] = quantity } };

    public StockEntry Settle(string orderId, bool shipped) => this with
    {
        OnHand = shipped ? OnHand - Holds[orderId] : OnHand,
        Holds = Holds.Where(hold => hold.Key != orderId).ToDictionary(),
    };
}

/// <summary>Stored form of <see cref="Reservation"/>, readable as one, with the reason a reservation was refused.</summary>
internal sealed record ReservationEntry(string OrderId, IReadOnlyList<StockLine> Lines, ReservationStatus Status, string? Reason = null);

/// <summary>
/// Stock in two KV buckets, without a transaction across keys. An order is reserved in two steps: put a hold on every
/// SKU, then create the reservation record. That one record decides the outcome; release and commit change it first
/// and settle the holds afterwards. Every step can be repeated, so a crash at any point is repaired when the
/// request is delivered again: missing holds are added, leftover holds are settled according to the record.
/// </summary>
internal sealed partial class InventoryStore(INatsKVContext keyValue)
{
    private const int DefaultStock = 50;
    private static readonly Dictionary<string, int> LowStock = new() { ["KBD-006"] = 5 };

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        INatsKVStore stock = await StockAsync(cancellationToken);
        foreach (Product product in Catalog.Products)
        {
            await TryCreateAsync(stock, product.Sku, new StockEntry(product.Sku, product.Name,
                LowStock.GetValueOrDefault(product.Sku, DefaultStock), new Dictionary<string, int>()), cancellationToken);
        }
    }

    public async Task<StockList> ListAsync(CancellationToken cancellationToken)
    {
        INatsKVStore stock = await StockAsync(cancellationToken);
        var items = new List<StockItem>();
        foreach (Product product in Catalog.Products)
        {
            StockEntry entry = (await GetStockAsync(stock, product.Sku, cancellationToken)).Value!;
            items.Add(new StockItem(entry.Sku, entry.Name, entry.OnHand, entry.Reserved));
        }

        return new StockList(items);
    }

    public async Task<InventoryResult> ReserveAsync(ReserveStock request, CancellationToken cancellationToken)
    {
        string orderId = ValidOrderId(request.OrderId);
        if (request.Lines is not { Count: > 0 } || request.Lines.Any(line => line is not { Quantity: > 0 and <= 1_000_000 } || Catalog.Find(line.Sku) is null))
        {
            throw new NatsSvcEndpointException(400, "Lines need a known SKU and a positive quantity.");
        }

        StockLine[] lines = [.. request.Lines.GroupBy(line => line.Sku).Select(sku => new StockLine(sku.Key, sku.Sum(line => line.Quantity)))];
        INatsKVStore stock = await StockAsync(cancellationToken);
        INatsKVStore reservations = await ReservationsAsync(cancellationToken);

        return await RetryAsync(async () =>
        {
            // Stock is read before the record. If another attempt finishes this order in between, it changed the
            // stock too, so a late hold fails its revision check instead of reserving a second time.
            var entries = new List<NatsKVEntry<StockEntry>>();
            foreach (StockLine line in lines)
            {
                entries.Add(await GetStockAsync(stock, line.Sku, cancellationToken));
            }

            if (await GetReservationAsync(reservations, orderId, cancellationToken) is { Value: { } existing })
            {
                if (existing.Status != ReservationStatus.Released)
                {
                    return new InventoryResult(true, null);
                }

                await SettleAsync(stock, orderId, shipped: false, cancellationToken);
                return new InventoryResult(false, existing.Reason);
            }

            string[] shortages = [.. lines.Zip(entries, (line, entry) => (line, stock: entry.Value!))
                .Where(pair => !pair.stock.Holds.ContainsKey(orderId) && pair.stock.Available < pair.line.Quantity)
                .Select(pair => $"{pair.stock.Name} ({pair.line.Quantity} ordered, {Math.Max(0, pair.stock.Available)} available)")];
            if (shortages.Length > 0)
            {
                string reason = $"Insufficient stock: {string.Join(", ", shortages)}.";
                if (!await TryCreateAsync(reservations, orderId,
                    new ReservationEntry(orderId, lines, ReservationStatus.Released, reason), cancellationToken))
                {
                    return null;
                }

                await SettleAsync(stock, orderId, shipped: false, cancellationToken);
                return new InventoryResult(false, reason);
            }

            foreach ((StockLine line, NatsKVEntry<StockEntry> entry) in lines.Zip(entries))
            {
                if (!entry.Value!.Holds.ContainsKey(orderId)
                    && !await TryUpdateAsync(stock, line.Sku, entry.Value.Hold(orderId, line.Quantity), entry.Revision, cancellationToken))
                {
                    return null;
                }
            }

            return await TryCreateAsync(reservations, orderId, new ReservationEntry(orderId, lines, ReservationStatus.Reserved), cancellationToken)
                ? new InventoryResult(true, null)
                : null;
        }, cancellationToken);
    }

    public Task<InventoryResult> ReleaseAsync(ReleaseStock request, CancellationToken cancellationToken) =>
        FinishAsync(ValidOrderId(request.OrderId), ReservationStatus.Released, "The order has already shipped.", cancellationToken);

    public Task<InventoryResult> CommitAsync(CommitStock request, CancellationToken cancellationToken) =>
        FinishAsync(ValidOrderId(request.OrderId), ReservationStatus.Committed, "The order has no active reservation.", cancellationToken);

    public async Task<StockList> RestockAsync(RestockItem request, CancellationToken cancellationToken)
    {
        if (request.Sku is null || Catalog.Find(request.Sku) is null || request.Quantity is < 1 or > 1000)
        {
            throw new NatsSvcEndpointException(400, "Restocking needs a known SKU and a quantity from 1 to 1000.");
        }

        INatsKVStore stock = await StockAsync(cancellationToken);
        await ChangeStockAsync(stock, request.Sku, entry => entry with { OnHand = entry.OnHand + request.Quantity }, cancellationToken);
        return await ListAsync(cancellationToken);
    }

    /// <summary>Release and commit race on the revision of the same record, so exactly one of them wins.</summary>
    private async Task<InventoryResult> FinishAsync(string orderId, ReservationStatus target, string refusal, CancellationToken cancellationToken)
    {
        INatsKVStore reservations = await ReservationsAsync(cancellationToken);
        InventoryResult result = await RetryAsync(async () =>
        {
            NatsKVEntry<ReservationEntry>? current = await GetReservationAsync(reservations, orderId, cancellationToken);
            if (current is not { Value: { } record })
            {
                // Releasing an unknown order leaves a record, so a reservation that arrives late is refused.
                return target == ReservationStatus.Committed ? new InventoryResult(false, refusal)
                    : await TryCreateAsync(reservations, orderId, new ReservationEntry(orderId, [], target,
                        "The order was cancelled before stock was reserved."), cancellationToken) ? new InventoryResult(true, null)
                    : null;
            }

            if (record.Status == ReservationStatus.Reserved)
            {
                string? reason = target == ReservationStatus.Released ? "The reservation was released." : null;
                return await TryUpdateAsync(reservations, orderId, record with { Status = target, Reason = reason },
                    current.Value.Revision, cancellationToken) ? new InventoryResult(true, null) : null;
            }

            return record.Status == target ? new InventoryResult(true, null) : new InventoryResult(false, refusal);
        }, cancellationToken);

        if (result.Success)
        {
            await SettleAsync(await StockAsync(cancellationToken), orderId, target == ReservationStatus.Committed, cancellationToken);
        }

        return result;
    }

    private static async Task SettleAsync(INatsKVStore stock, string orderId, bool shipped, CancellationToken cancellationToken)
    {
        // All SKUs, because an attempt that crashed before writing its record leaves holds the record does not list.
        foreach (Product product in Catalog.Products)
        {
            await ChangeStockAsync(stock, product.Sku,
                entry => entry.Holds.ContainsKey(orderId) ? entry.Settle(orderId, shipped) : entry, cancellationToken);
        }
    }

    private static Task<StockEntry> ChangeStockAsync(INatsKVStore stock, string sku, Func<StockEntry, StockEntry> change, CancellationToken cancellationToken) =>
        RetryAsync(async () =>
        {
            NatsKVEntry<StockEntry> entry = await GetStockAsync(stock, sku, cancellationToken);
            StockEntry changed = change(entry.Value!);
            return ReferenceEquals(changed, entry.Value) || await TryUpdateAsync(stock, sku, changed, entry.Revision, cancellationToken)
                ? changed
                : null;
        }, cancellationToken);

    /// <summary>Repeats an attempt that lost a revision race (null) from a fresh read.</summary>
    private static async Task<T> RetryAsync<T>(Func<Task<T?>> attempt, CancellationToken cancellationToken) where T : class
    {
        for (int tries = 0; tries < 100; tries++)
        {
            if (await attempt() is { } result)
            {
                return result;
            }

            await Task.Delay(Random.Shared.Next(1, 20), cancellationToken);
        }

        throw new TimeoutException("The stock is changing too quickly.");
    }

    private static async Task<bool> TryCreateAsync<T>(INatsKVStore store, string key, T value, CancellationToken cancellationToken) =>
        Written(await store.TryCreateAsync(key, value, cancellationToken: cancellationToken));

    private static async Task<bool> TryUpdateAsync<T>(INatsKVStore store, string key, T value, ulong revision, CancellationToken cancellationToken) =>
        Written(await store.TryUpdateAsync(key, value, revision, cancellationToken: cancellationToken));

    private static bool Written(NatsResult<ulong> result) =>
        result.Success || (result.Error is NatsKVCreateException or NatsKVWrongLastRevisionException ? false : throw result.Error);

    private static async Task<NatsKVEntry<StockEntry>> GetStockAsync(INatsKVStore stock, string sku, CancellationToken cancellationToken) =>
        await stock.GetEntryAsync<StockEntry>(sku, cancellationToken: cancellationToken);

    private static async Task<NatsKVEntry<ReservationEntry>?> GetReservationAsync(INatsKVStore reservations, string orderId, CancellationToken cancellationToken)
    {
        NatsResult<NatsKVEntry<ReservationEntry>> result = await reservations.TryGetEntryAsync<ReservationEntry>(orderId, cancellationToken: cancellationToken);
        return result.Success ? result.Value : result.Error is NatsKVKeyNotFoundException ? null : throw result.Error;
    }

    private ValueTask<INatsKVStore> StockAsync(CancellationToken cancellationToken) => keyValue.GetStoreAsync(Topology.Buckets.Stock, cancellationToken);

    private ValueTask<INatsKVStore> ReservationsAsync(CancellationToken cancellationToken) =>
        keyValue.GetStoreAsync(Topology.Buckets.Reservations, cancellationToken);

    private static string ValidOrderId(string? orderId) => orderId is not null && KeyPattern.IsMatch(orderId)
        ? orderId
        : throw new NatsSvcEndpointException(400, "The order id is not valid.");

    [GeneratedRegex("^[-_A-Za-z0-9]{1,100}$")]
    private static partial Regex KeyPattern { get; }
}
