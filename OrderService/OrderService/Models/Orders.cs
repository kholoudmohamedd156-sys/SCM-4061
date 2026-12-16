namespace OrderService.Models;

public class Order
{
    public string Id { get; set; } = "";
    public string ResourceId { get; set; } = "";
    public int Quantity { get; set; }
    public string Customer { get; set; } = "";
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public record CreateOrderRequest(string? ResourceId, int Quantity, string? Customer);
public record UpdateOrderRequest(int Quantity);