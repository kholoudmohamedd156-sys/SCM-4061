using Microsoft.AspNetCore.Mvc;
using OrderService.Models;
using OrderService.Services;

namespace OrderService.Controllers;

[ApiController]
public class OrdersController : ControllerBase
{
    private readonly OrderStore _store;
    private readonly InventoryGateway _inventory;

    public OrdersController(OrderStore store, InventoryGateway inventory)
    {
        _store = store;
        _inventory = inventory;
    }

    [HttpGet("api/orders")]
    public IActionResult List() => Ok(_store.All());

    [HttpGet("api/orders/{id}")]
    public IActionResult Get(string id)
    {
        var order = _store.Get(id);
        return order is null ? NotFound(new { error = $"Order '{id}' not found" }) : Ok(order);
    }

    [HttpPost("api/orders")]
    public async Task<IActionResult> Create([FromBody] CreateOrderRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.ResourceId))
            return BadRequest(new { error = "resourceId is required" });
        if (req.Quantity <= 0)
            return BadRequest(new { error = "quantity must be greater than 0" });
        if (string.IsNullOrWhiteSpace(req.Customer))
            return BadRequest(new { error = "customer is required" });

        var id = _store.NextId();
        var result = await _inventory.ReserveAsync(id, req.ResourceId, req.Quantity);
        if (!result.Ok)
        {
            var status = result.HttpStatus == 404 ? 400 : result.HttpStatus;
            return StatusCode(status, new { error = result.Message });
        }

        var order = new Order
        {
            Id = id,
            ResourceId = req.ResourceId,
            Quantity = req.Quantity,
            Customer = req.Customer
        };
        _store.Add(order);
        return CreatedAtAction(nameof(Get), new { id }, order);
    }

    [HttpPut("api/orders/{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateOrderRequest req)
    {
        var order = _store.Get(id);
        if (order is null) return NotFound(new { error = $"Order '{id}' not found" });
        if (order.Status != "Active") return Conflict(new { error = "Order is cancelled" });
        if (req.Quantity <= 0) return BadRequest(new { error = "quantity must be greater than 0" });

        var result = await _inventory.AdjustAsync(id, req.Quantity);
        if (!result.Ok) return StatusCode(result.HttpStatus, new { error = result.Message });

        order.Quantity = req.Quantity;
        return Ok(order);
    }

    [HttpDelete("api/orders/{id}")]
    public async Task<IActionResult> Cancel(string id)
    {
        var order = _store.Get(id);
        if (order is null) return NotFound(new { error = $"Order '{id}' not found" });
        if (order.Status != "Active") return Conflict(new { error = "Order is already cancelled" });

        var result = await _inventory.ReleaseAsync(id);
        if (!result.Ok) return StatusCode(result.HttpStatus, new { error = result.Message });

        order.Status = "Cancelled";
        return NoContent();
    }

    [HttpPost("api/admin/reset")]
    public async Task<IActionResult> Reset()
    {
        await _inventory.ResetAsync();
        _store.Clear();
        return Ok(new { message = "Data reset to initial values" });
    }
}