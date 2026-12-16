using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OrderService.Services;

public static class WebSocketEndpoint
{
    public static async Task HandleAsync(HttpContext ctx, WebSocketHub hub, InventoryGateway inventory)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsync("WebSocket connection required");
            return;
        }

        using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
        var id = hub.Add(socket);
        var buffer = new byte[4096];

        try
        {
            while (socket.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                    break;
                }

                await HandleMessageAsync(id, Encoding.UTF8.GetString(ms.ToArray()), hub, inventory);
            }
        }
        catch (WebSocketException) { }
        finally { hub.Remove(id); }
    }

    private static async Task HandleMessageAsync(Guid id, string text, WebSocketHub hub, InventoryGateway inventory)
    {
        string? action = null;
        string? resourceId = null;

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException("Message must be a JSON object");

            if (root.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String)
                action = a.GetString();
            if (root.TryGetProperty("resourceId", out var r) && r.ValueKind == JsonValueKind.String)
                resourceId = r.GetString();
        }
        catch (JsonException)
        {
            await hub.SendToAsync(id, new { type = "error", message = "Invalid JSON message" });
            return;
        }

        if (action != "subscribe")
        {
            await hub.SendToAsync(id, new
            {
                type = "error",
                message = "Unsupported action. Send {\"action\":\"subscribe\",\"resourceId\":\"...\"}"
            });
            return;
        }

        if (string.IsNullOrWhiteSpace(resourceId))
        {
            await hub.SendToAsync(id, new { type = "error", message = "resourceId is required" });
            return;
        }

        var check = await inventory.GetAvailabilityAsync(resourceId);
        if (!check.Ok)
        {
            await hub.SendToAsync(id, new { type = "error", message = check.Message });
            return;
        }

        hub.Subscribe(id, resourceId);
        await hub.SendToAsync(id, new { type = "subscribed", resourceId, remaining = check.Remaining });
    }
}