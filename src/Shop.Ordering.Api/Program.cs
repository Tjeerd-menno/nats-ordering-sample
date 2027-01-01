using Shop.Ordering.Api;
using Shop.Persistence;
using Shop.ServiceDefaults;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Hosted services start in this order: NATS topology, migrations, outbox publisher, progress consumer.
builder.AddShopDefaults();
builder.AddShopMessaging();
builder.AddShopDatabase<OrderingDbContext>("ordering");
builder.AddShopAuthentication();
builder.Services.AddSingleton<LiveOrders>();
builder.Services.AddHostedService<ProgressConsumer>();
// Malformed JSON is a plain 400 in every environment instead of an exception in Development.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

WebApplication app = builder.Build();

// Explicit order, so that 401 and 403 responses also get a problem details body.
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapShopDefaults();
app.MapOrders();

await app.RunAsync();
