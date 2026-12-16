using Grpc.Core;
using InventoryService.Protos;

namespace OrderService.Services;

public record GatewayResult(bool Ok, int HttpStatus, string Message, int Remaining);

public class InventoryGateway
{
    private readonly Stock.StockClient _client;

    public InventoryGateway(Stock.StockClient client) => _client = client;

    private static GatewayResult Map(RpcException ex) => ex.StatusCode switch
    {
        StatusCode.InvalidArgument => new(false, 400, ex.Status.Detail, 0),
        StatusCode.NotFound => new(false, 404, ex.Status.Detail, 0),
        StatusCode.AlreadyExists => new(false, 409, ex.Status.Detail, 0),
        StatusCode.FailedPrecondition => new(false, 409, ex.Status.Detail, 0),
        _ => new(false, 503, "Inventory service is unavailable", 0)
    };

    private static async Task<GatewayResult> Call(Func<Task<ChangeReply>> action)
    {
        try
        {
            var reply = await action();
            return new(true, 200, "OK", reply.Remaining);
        }
        catch (RpcException ex)
        {
            return Map(ex);
        }
    }

    public Task<GatewayResult> ReserveAsync(string txId, string resourceId, int qty) =>
        Call(async () => await _client.ReserveAsync(new ReserveRequest
        {
            TransactionId = txId,
            ResourceId = resourceId,
            Quantity = qty
        }));

    public Task<GatewayResult> AdjustAsync(string txId, int newQty) =>
        Call(async () => await _client.AdjustAsync(new AdjustRequest
        {
            TransactionId = txId,
            NewQuantity = newQty
        }));

    public Task<GatewayResult> ReleaseAsync(string txId) =>
        Call(async () => await _client.ReleaseAsync(new ReleaseRequest { TransactionId = txId }));

    public async Task<GatewayResult> GetAvailabilityAsync(string resourceId)
    {
        try
        {
            var reply = await _client.GetAvailabilityAsync(new ResourceRequest { ResourceId = resourceId });
            return new(true, 200, "OK", reply.Available);
        }
        catch (RpcException ex)
        {
            return Map(ex);
        }
    }

    public async Task ResetAsync() => await _client.ResetAsync(new ResetRequest());
}