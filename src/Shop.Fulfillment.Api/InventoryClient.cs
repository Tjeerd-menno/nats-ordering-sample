using NATS.Client.Core;
using NATS.Net;
using Shop.Contracts;

namespace Shop.Fulfillment.Api;

/// <summary>
/// Calls the inventory NATS micro-service. Service errors surface as NatsSvcEndpointException, an absent or
/// silent service as another NatsException. Release and commit may be repeated safely.
/// </summary>
internal sealed class InventoryClient(INatsConnection connection)
{
    public Task<StockList> ListAsync(CancellationToken cancellationToken) =>
        RequestAsync<object?, StockList>(Topology.Inventory.List, null, cancellationToken);

    public Task<StockList> RestockAsync(string sku, int quantity, CancellationToken cancellationToken) =>
        RequestAsync<RestockItem, StockList>(Topology.Inventory.Restock, new(sku, quantity), cancellationToken);

    public Task<InventoryResult> ReserveAsync(string orderId, IReadOnlyList<OrderLine> lines, CancellationToken cancellationToken) =>
        RequestAsync<ReserveStock, InventoryResult>(Topology.Inventory.Reserve,
            new(orderId, [.. lines.Select(line => new StockLine(line.Sku, line.Quantity))]), cancellationToken);

    public Task<InventoryResult> ReleaseAsync(string orderId, CancellationToken cancellationToken) =>
        RequestAsync<ReleaseStock, InventoryResult>(Topology.Inventory.Release, new(orderId), cancellationToken);

    public Task<InventoryResult> CommitAsync(string orderId, CancellationToken cancellationToken) =>
        RequestAsync<CommitStock, InventoryResult>(Topology.Inventory.Commit, new(orderId), cancellationToken);

    private async Task<TResponse> RequestAsync<TRequest, TResponse>(string subject, TRequest request, CancellationToken cancellationToken) =>
        (await connection.RequestAsync<TRequest, TResponse>(subject, request, cancellationToken: cancellationToken)).EnsureServiceSuccess().Data
        ?? throw new NatsException($"Inventory sent an empty reply on {subject}.");
}
