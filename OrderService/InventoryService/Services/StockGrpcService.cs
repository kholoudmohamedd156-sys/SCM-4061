using Grpc.Core;
using InventoryService.Protos;

namespace InventoryService.Services;

public class StockGrpcService : Stock.StockBase
{
    private readonly InventoryStore _store;

    public StockGrpcService(InventoryStore store) => _store = store;

    private static int Unwrap(StoreResult r)
    {
        if (!r.Ok) throw new RpcException(new Status(r.Code, r.Message));
        return r.Remaining;
    }

    public override Task<AvailabilityReply> GetAvailability(ResourceRequest request, ServerCallContext context)
    {
        var available = Unwrap(_store.Get(request.ResourceId));
        return Task.FromResult(new AvailabilityReply { ResourceId = request.ResourceId, Available = available });
    }

    public override Task<ChangeReply> Reserve(ReserveRequest request, ServerCallContext context)
    {
        var remaining = Unwrap(_store.Reserve(request.TransactionId, request.ResourceId, request.Quantity));
        return Task.FromResult(new ChangeReply { Remaining = remaining });
    }

    public override Task<ChangeReply> Adjust(AdjustRequest request, ServerCallContext context)
    {
        var remaining = Unwrap(_store.Adjust(request.TransactionId, request.NewQuantity));
        return Task.FromResult(new ChangeReply { Remaining = remaining });
    }

    public override Task<ChangeReply> Release(ReleaseRequest request, ServerCallContext context)
    {
        var remaining = Unwrap(_store.Release(request.TransactionId));
        return Task.FromResult(new ChangeReply { Remaining = remaining });
    }

    public override Task<ResetReply> Reset(ResetRequest request, ServerCallContext context)
    {
        _store.Reset();
        return Task.FromResult(new ResetReply());
    }
}