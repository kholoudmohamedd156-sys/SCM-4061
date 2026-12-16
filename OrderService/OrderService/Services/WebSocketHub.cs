using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace OrderService.Services;

public class WebSocketHub
{
    private class Client
    {
        public WebSocket Socket { get; init; } = null!;
        public HashSet<string> Resources { get; } = new();
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<Guid, Client> _clients = new();

    public Guid Add(WebSocket socket)
    {
        var id = Guid.NewGuid();
        _clients[id] = new Client { Socket = socket };
        return id;
    }

    public void Remove(Guid id) => _clients.TryRemove(id, out _);

    public void Subscribe(Guid id, string resourceId)
    {
        if (_clients.TryGetValue(id, out var c))
        {
            lock (c.Resources) c.Resources.Add(resourceId);
        }
    }

    public Task SendToAsync(Guid id, object message) =>
        _clients.TryGetValue(id, out var c) ? SendAsync(c, message) : Task.CompletedTask;

    private static async Task SendAsync(Client c, object message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        await c.SendLock.WaitAsync();
        try
        {
            if (c.Socket.State == WebSocketState.Open)
                await c.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (WebSocketException) { }
        finally { c.SendLock.Release(); }
    }

    public async Task NotifyAsync(string transactionId, string resourceId, string eventType, int remaining)
    {
        var evt = new { type = "event", transactionId, resourceId, eventType, remaining };
        var targets = _clients.Values
            .Where(c => { lock (c.Resources) return c.Resources.Contains(resourceId); })
            .ToList();
        await Task.WhenAll(targets.Select(c => SendAsync(c, evt)));
    }
}