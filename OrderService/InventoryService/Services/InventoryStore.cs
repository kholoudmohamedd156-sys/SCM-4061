using Grpc.Core;

namespace InventoryService.Services;

public record StoreResult(bool Ok, StatusCode Code, string Message, int Remaining);

public class InventoryStore
{
    private readonly object _lock = new();
    private readonly Dictionary<string, int> _initial;
    private readonly Dictionary<string, int> _minRetained;
    private Dictionary<string, int> _available;
    private readonly Dictionary<string, (string ResourceId, int Quantity)> _reservations = new();

    public InventoryStore(IConfiguration config)
    {
        _initial = config.GetSection("Inventory:Resources").Get<Dictionary<string, int>>() ?? new();
        _minRetained = config.GetSection("Inventory:MinRetained").Get<Dictionary<string, int>>() ?? new();
        _available = new Dictionary<string, int>(_initial);
    }

    private int Min(string resourceId) => _minRetained.TryGetValue(resourceId, out var m) ? m : 0;

    private static StoreResult Fail(StatusCode code, string msg) => new(false, code, msg, 0);

    public StoreResult Get(string resourceId)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(resourceId) || !_available.TryGetValue(resourceId, out var a))
                return Fail(StatusCode.NotFound, $"Unknown resource '{resourceId}'");
            return new(true, StatusCode.OK, "OK", a);
        }
    }

    public StoreResult Reserve(string txId, string resourceId, int qty)
    {
        if (string.IsNullOrWhiteSpace(txId)) return Fail(StatusCode.InvalidArgument, "transaction_id is required");
        if (qty <= 0) return Fail(StatusCode.InvalidArgument, "quantity must be greater than 0");
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(resourceId) || !_available.ContainsKey(resourceId))
                return Fail(StatusCode.NotFound, $"Unknown resource '{resourceId}'");
            if (_reservations.ContainsKey(txId))
                return Fail(StatusCode.AlreadyExists, $"Transaction '{txId}' already has a reservation");
            if (_available[resourceId] - qty < Min(resourceId))
                return Fail(StatusCode.FailedPrecondition,
                    $"Insufficient capacity: available={_available[resourceId]}, requested={qty}, must retain at least {Min(resourceId)}");

            _available[resourceId] -= qty;
            _reservations[txId] = (resourceId, qty);
            return new(true, StatusCode.OK, "OK", _available[resourceId]);
        }
    }

    public StoreResult Adjust(string txId, int newQty)
    {
        if (newQty <= 0) return Fail(StatusCode.InvalidArgument, "new_quantity must be greater than 0");
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(txId) || !_reservations.TryGetValue(txId, out var r))
                return Fail(StatusCode.NotFound, $"No active reservation for transaction '{txId}'");

            var delta = newQty - r.Quantity;
            if (_available[r.ResourceId] - delta < Min(r.ResourceId))
                return Fail(StatusCode.FailedPrecondition,
                    $"Insufficient capacity: available={_available[r.ResourceId]}, extra needed={delta}, must retain at least {Min(r.ResourceId)}");

            _available[r.ResourceId] -= delta;
            _reservations[txId] = (r.ResourceId, newQty);
            return new(true, StatusCode.OK, "OK", _available[r.ResourceId]);
        }
    }

    public StoreResult Release(string txId)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(txId) || !_reservations.TryGetValue(txId, out var r))
                return Fail(StatusCode.NotFound, $"No active reservation for transaction '{txId}' (unknown or already released)");

            _available[r.ResourceId] += r.Quantity;
            _reservations.Remove(txId);
            return new(true, StatusCode.OK, "OK", _available[r.ResourceId]);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _available = new Dictionary<string, int>(_initial);
            _reservations.Clear();
        }
    }
}