using Microsoft.EntityFrameworkCore;
using NATS.Client.Core;
using Shop.Fulfillment.Api;
using Shop.Persistence;
using Shop.ServiceDefaults;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopAuthentication();
// Hosted services start in this order: topology, migrations, then the consumer.
builder.AddShopMessaging();
builder.AddShopDatabase<FulfillmentDbContext>("fulfillment");
builder.Services.AddSingleton<InventoryClient>();
builder.Services.AddScoped<OrderEventHandler>();
builder.Services.AddHostedService<OrderEventConsumer>();

WebApplication app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception switch
    {
        BadHttpRequestException badRequest => badRequest.StatusCode,
        NatsException or DbUpdateException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    },
});
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapShopDefaults();
app.MapFulfillment();
app.Run();
