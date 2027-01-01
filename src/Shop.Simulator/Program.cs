using Shop.ServiceDefaults;
using Shop.Simulator;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.AddShopDefaults();
builder.Services.AddSingleton(TimeProvider.System);
// Named clients, because the singletons below outlive a typed client's handler rotation.
builder.Services.AddHttpClient(TokenSource.HttpClientName, client =>
    client.BaseAddress = new Uri(builder.Configuration["Identity:Issuer"] ?? "http://localhost:7400/"));
builder.Services.AddHttpClient(OrderSimulator.HttpClientName, client =>
    client.BaseAddress = new Uri(builder.Configuration["Simulator:OrderingUrl"] ?? "http://localhost:7421"));
builder.Services.AddSingleton<TokenSource>();
builder.Services.AddHostedService<OrderSimulator>();

await builder.Build().RunAsync();
