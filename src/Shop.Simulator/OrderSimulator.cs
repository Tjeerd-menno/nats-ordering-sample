using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Shop.Contracts;

namespace Shop.Simulator;

/// <summary>Places a random small order every Simulator:IntervalSeconds, like any other API client.</summary>
public sealed partial class OrderSimulator(IHttpClientFactory clients, TokenSource tokens, IConfiguration configuration,
    TimeProvider clock, ILogger<OrderSimulator> logger) : BackgroundService
{
    public const string HttpClientName = "ordering";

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
        StockLine[] lines = [.. Random.Shared.GetItems([.. Catalog.Products], Random.Shared.Next(1, 4))
            .DistinctBy(product => product.Sku)
            .Select(product => new StockLine(product.Sku, Random.Shared.Next(1, 4)))];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ordering/orders")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(cancellationToken)) },
            Content = JsonContent.Create(new { lines, shipTo = Random.Shared.GetItems(Addresses, 1)[0] }),
        };
        using HttpClient http = clients.CreateClient(HttpClientName);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            tokens.Forget();
        }

        response.EnsureSuccessStatusCode();
        Order? order = await response.Content.ReadFromJsonAsync<Order>(cancellationToken);
        LogPlaced(order?.Id, order?.Lines.Count, order?.Total);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulator:Enabled is false; idling.")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Placed order {OrderId}: {Lines} lines, {Total}.")]
    private partial void LogPlaced(string? orderId, int? lines, decimal? total);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Placing an order failed; trying again next interval. {Reason}")]
    private partial void LogFailed(string reason);
}
