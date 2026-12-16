using System.Net.WebSockets;
using System.Text;

var resource = args.Length > 0 ? args[0] : "4061-R1";
var url = args.Length > 1 ? args[1] : "ws://localhost:5001/ws";
var token = args.Length > 2 ? args[2] : Environment.GetEnvironmentVariable("WS_TOKEN");

using var ws = new ClientWebSocket();
if (!string.IsNullOrEmpty(token))
    ws.Options.SetRequestHeader("Authorization", $"Bearer {token}");

try
{
    await ws.ConnectAsync(new Uri(url), CancellationToken.None);
}
catch (WebSocketException ex)
{
    Console.WriteLine($"Connection rejected: {ex.Message}");
    return;
}
Console.WriteLine($"Connected to {url}");

var subscribe = $"{{\"action\":\"subscribe\",\"resourceId\":\"{resource}\"}}";
await ws.SendAsync(Encoding.UTF8.GetBytes(subscribe), WebSocketMessageType.Text, true, CancellationToken.None);

var buffer = new byte[4096];
while (ws.State == WebSocketState.Open)
{
    var result = await ws.ReceiveAsync(buffer, CancellationToken.None);
    if (result.MessageType == WebSocketMessageType.Close) break;
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {Encoding.UTF8.GetString(buffer, 0, result.Count)}");
}