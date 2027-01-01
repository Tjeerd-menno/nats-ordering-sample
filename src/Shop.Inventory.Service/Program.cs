using Shop.Inventory.Service;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.AddInventory();
await builder.Build().RunAsync();
