using NATS.Client.Core;
using NATS.Client.Services;
using Shop.Contracts;
using Shop.ServiceDefaults;

namespace Shop.Inventory.Service;

public static class InventoryExtensions
{
    public static void AddInventory(this IHostApplicationBuilder builder)
    {
        builder.AddShopDefaults();
        builder.AddShopMessaging();
        builder.Services.AddSingleton<InventoryStore>();
        builder.Services.AddHostedService<InventoryWorker>();
    }
}

/// <summary>Seeds the stock and exposes <see cref="InventoryStore"/> as a discoverable NATS micro-service.</summary>
internal sealed partial class InventoryWorker(INatsConnection connection, InventoryStore store, ILogger<InventoryWorker> logger) : IHostedService
{
    private INatsSvcServer? _service;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.SeedAsync(cancellationToken);
        _service = await new NatsSvcContext(connection).AddServiceAsync(
            new NatsSvcConfig(Topology.Inventory.ServiceName, Topology.Inventory.ServiceVersion)
            {
                Description = "Stock levels and order reservations of the sample shop",
                QueueGroup = Topology.Inventory.QueueGroup,
            }, cancellationToken);

        await AddAsync<object, StockList>("list", Topology.Inventory.List, "Lists the stock of every SKU",
            (_, ct) => store.ListAsync(ct), cancellationToken);
        await AddAsync<ReserveStock, InventoryResult>("reserve", Topology.Inventory.Reserve,
            "Reserves all lines of an order or none. Idempotent per order", store.ReserveAsync, cancellationToken);
        await AddAsync<ReleaseStock, InventoryResult>("release", Topology.Inventory.Release,
            "Gives reserved stock back after a cancellation. Idempotent per order", store.ReleaseAsync, cancellationToken);
        await AddAsync<CommitStock, InventoryResult>("commit", Topology.Inventory.Commit,
            "Takes reserved stock off the shelf when an order ships. Idempotent per order", store.CommitAsync, cancellationToken);
        await AddAsync<RestockItem, StockList>("restock", Topology.Inventory.Restock,
            "Adds 1 to 1000 items to the on-hand stock of a SKU", store.RestockAsync, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_service is not null)
        {
            await _service.DisposeAsync();
        }
    }

    private async Task AddAsync<TRequest, TResponse>(string name, string subject, string description,
        Func<TRequest, CancellationToken, Task<TResponse>> handle, CancellationToken cancellationToken) where TRequest : class =>
        await _service!.AddEndpointAsync<TRequest>(async message =>
        {
            try
            {
                // Only "list" has no body.
                if (message.Exception is not null || (message.Data is null && typeof(TRequest) != typeof(object)))
                {
                    throw new NatsSvcEndpointException(400, "The request body is not valid.");
                }

                // Stop waits for the handler, so a request that was picked up is finished.
                await message.ReplyAsync(await handle(message.Data!, CancellationToken.None));
            }
            catch (NatsSvcEndpointException exception)
            {
                await message.ReplyErrorAsync(exception.Code, exception.Message);
            }
            catch (Exception exception)
            {
                LogFailed(name, exception);
                await message.ReplyErrorAsync(500, "Inventory could not complete the request.");
            }
        }, name, subject, metadata: new Dictionary<string, string> { ["description"] = description }, cancellationToken: cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Inventory request {Endpoint} failed.")]
    private partial void LogFailed(string endpoint, Exception exception);
}
