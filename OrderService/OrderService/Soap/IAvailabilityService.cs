using System.Runtime.Serialization;
using CoreWCF;

namespace OrderService.Soap;

[DataContract(Namespace = "http://scm4061/availability")]
public class AvailabilityResult
{
    [DataMember] public string ResourceId { get; set; } = "";
    [DataMember] public int Available { get; set; }
}

[ServiceContract(Namespace = "http://scm4061/availability")]
public interface IAvailabilityService
{
    [OperationContract]
    Task<AvailabilityResult> GetAvailability(string resourceId);
}
