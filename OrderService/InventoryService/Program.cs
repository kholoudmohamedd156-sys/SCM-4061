using InventoryService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGrpc();
builder.Services.AddSingleton<InventoryStore>();

var app = builder.Build();

app.MapGrpcService<StockGrpcService>();
app.MapGet("/", () => "Inventory gRPC service is running");

app.Run();