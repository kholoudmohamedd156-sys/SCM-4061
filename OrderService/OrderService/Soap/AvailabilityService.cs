using CoreWCF;
using OrderService.Services;

namespace OrderService.Soap;

public class AvailabilityService : IAvailabilityService
{
    private readonly InventoryGateway _inventory;

    public AvailabilityService(InventoryGateway inventory) => _inventory = inventory;

    public async Task<AvailabilityResult> GetAvailability(string resourceId)
    {
        var result = await _inventory.GetAvailabilityAsync(resourceId);
        if (!result.Ok)
            throw new FaultException(result.Message, new FaultCode("InvalidResource"));

        return new AvailabilityResult { ResourceId = resourceId, Available = result.Remaining };
    }
}
