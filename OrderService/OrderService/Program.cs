using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Grpc.Net.Client;
using InventoryService.Protos;
using OrderService.Services;
using OrderService.Soap;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var inventoryUrl = builder.Configuration["Inventory:GrpcUrl"] ?? "http://localhost:5002";
builder.Services.AddSingleton(new Stock.StockClient(GrpcChannel.ForAddress(inventoryUrl)));
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<InventoryGateway>();
builder.Services.AddTransient<AvailabilityService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<AvailabilityService>();
    serviceBuilder.AddServiceEndpoint<AvailabilityService, IAvailabilityService>(
        new BasicHttpBinding(), "/soap/availability");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.MapControllers();
app.Run();