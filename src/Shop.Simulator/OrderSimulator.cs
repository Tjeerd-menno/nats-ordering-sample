using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Shop.Contracts;

namespace Shop.Simulator;

/// <summary>
/// Places a random small order every Simulator:IntervalSeconds, like any other API client. Orders nobody packed within
/// Simulator:CancelAfterMinutes are cancelled, so their stock comes back and the sample can run all day.
/// </summary>
public sealed partial class OrderSimulator(IHttpClientFactory clients, TokenSource tokens, IConfiguration configuration,
    TimeProvider clock, ILogger<OrderSimulator> logger) : BackgroundService
{
    public const string HttpClientName = "ordering";

    /// <summary>Everything except the scarce keyboard, which is left for people to try running out of stock.</summary>
    private static readonly Product[] Products = [.. Catalog.Products.Where(product => product.Sku != "KBD-006")];

    private static readonly ShippingAddress[] Addresses =
    [
        new("Noor Bakker", "Havenstraat 12", "Rotterdam", "3011 AB", "Netherlands"),
        new("Jonas Weber", "Lindenallee 4", "Hamburg", "20095", "Germany"),
        new("Elise Martin", "Rue des Lilas 27", "Lyon", "69003", "France"),
        new("Oliver Hughes", "18 Mill Lane", "Leeds", "LS1 4AP", "United Kingdom"),
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Simulator:Enabled", true))
        {
            LogDisabled();
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(configuration.GetValue("Simulator:IntervalSeconds", 20)), clock);
        try
        {
            do
            {
                try
                {
                    await PlaceOrderAsync(stoppingToken);
                    await CancelStaleOrdersAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    LogFailed(exception.Message);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    public async Task PlaceOrderAsync(CancellationToken cancellationToken)
    {
        StockLine[] lines = [.. Random.Shared.GetItems(Products, Random.Shared.Next(1, 4))
            .DistinctBy(product => product.Sku)
            .Select(product => new StockLine(product.Sku, Random.Shared.Next(1, 4)))];
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/api/ordering/orders",
            new { lines, shipTo = Random.Shared.GetItems(Addresses, 1)[0] }, cancellationToken);
        response.EnsureSuccessStatusCode();
        Order? order = await response.Content.ReadFromJsonAsync<Order>(cancellationToken);
        LogPlaced(order?.Id, order?.Lines.Count, order?.Total);
    }

    /// <summary>Reads the orders back from the API, so orders from before a restart are cleaned up too.</summary>
    public async Task CancelStaleOrdersAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset limit = clock.GetUtcNow() - TimeSpan.FromMinutes(configuration.GetValue("Simulator:CancelAfterMinutes", 5));
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/ordering/orders", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        Order[] orders = await response.Content.ReadFromJsonAsync<Order[]>(cancellationToken) ?? [];
        foreach (Order order in orders.Where(order => order.Status == OrderStatus.Accepted && order.PlacedAt < limit))
        {
            using HttpResponseMessage cancelled = await SendAsync(HttpMethod.Post, $"/api/ordering/orders/{order.Id}/cancel", null, cancellationToken);
            if (cancelled.StatusCode == HttpStatusCode.Conflict)
            {
                // The warehouse packed it in the meantime.
                continue;
            }

            cancelled.EnsureSuccessStatusCode();
            LogCancelled(order.Id);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(cancellationToken)) },
            Content = body is null ? null : JsonContent.Create(body),
        };
        using HttpClient http = clients.CreateClient(HttpClientName);
        HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            tokens.Forget();
        }

        return response;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulator:Enabled is false; idling.")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Placed order {OrderId}: {Lines} lines, {Total}.")]
    private partial void LogPlaced(string? orderId, int? lines, decimal? total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cancelled order {OrderId}, which nobody packed in time.")]
    private partial void LogCancelled(string orderId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Placing or cancelling orders failed; trying again next interval. {Reason}")]
    private partial void LogFailed(string reason);
}
