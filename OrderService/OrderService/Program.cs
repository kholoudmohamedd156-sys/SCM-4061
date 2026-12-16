using Grpc.Net.Client;
using InventoryService.Protos;
using OrderService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var inventoryUrl = builder.Configuration["Inventory:GrpcUrl"] ?? "http://localhost:5002";
builder.Services.AddSingleton(new Stock.StockClient(GrpcChannel.ForAddress(inventoryUrl)));
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<InventoryGateway>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapControllers();
app.Run();