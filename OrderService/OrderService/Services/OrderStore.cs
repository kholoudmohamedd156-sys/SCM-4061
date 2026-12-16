using System.Collections.Concurrent;
using OrderService.Models;

namespace OrderService.Services;

public class OrderStore
{
    private readonly ConcurrentDictionary<string, Order> _orders = new();
    private int _seq;

    public string NextId() => Interlocked.Increment(ref _seq).ToString();
    public void Add(Order o) => _orders[o.Id] = o;
    public Order? Get(string id) => _orders.TryGetValue(id, out var o) ? o : null;
    public IEnumerable<Order> All() => _orders.Values.OrderBy(o => int.Parse(o.Id));

    public void Clear()
    {
        _orders.Clear();
        Interlocked.Exchange(ref _seq, 0);
    }
}