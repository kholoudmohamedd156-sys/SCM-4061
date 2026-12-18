using System.Text;
using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Grpc.Net.Client;
using InventoryService.Protos;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.IdentityModel.Tokens;
using OrderService.Services;
using OrderService.Soap;

var builder = WebApplication.CreateBuilder(args);

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrEmpty(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Set Jwt__Key (at least 32 characters).");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var inventoryUrl = builder.Configuration["Inventory:GrpcUrl"] ?? "http://localhost:5002";
builder.Services.AddSingleton(new Stock.StockClient(GrpcChannel.ForAddress(inventoryUrl)));
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<InventoryGateway>();
builder.Services.AddSingleton<WebSocketHub>();
builder.Services.AddTransient<AvailabilityService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

app.UseWebSockets();
app.UseDefaultFiles();   // serves wwwroot/index.html (Swagger UI)
var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".yaml"] = "application/yaml";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });   // serves wwwroot/openapi.yaml
app.UseAuthentication();
app.UseAuthorization();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<AvailabilityService>();
    serviceBuilder.AddServiceEndpoint<AvailabilityService, IAvailabilityService>(
        new BasicHttpBinding(), "/soap/availability");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.MapOpenApi();
app.MapControllers();
app.Map("/ws", WebSocketEndpoint.HandleAsync).RequireAuthorization();

app.Run();