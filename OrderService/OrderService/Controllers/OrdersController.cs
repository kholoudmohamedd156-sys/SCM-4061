using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderService.Models;
using OrderService.Services;

namespace OrderService.Controllers;

[Authorize]
[ApiController]
public class OrdersController : ControllerBase
{
    private readonly OrderStore _store;
    private readonly InventoryGateway _inventory;
    private readonly WebSocketHub _hub;

    public OrdersController(OrderStore store, InventoryGateway inventory, WebSocketHub hub)
    {
        _store = store;
        _inventory = inventory;
        _hub = hub;
    }

    [HttpGet("api/orders")]
    public IActionResult List() => Ok(_store.All());

    [HttpGet("api/orders/{id}")]
    public IActionResult Get(string id)
    {
        var order = _store.Get(id);

        return order is null
            ? NotFound(new { error = $"Order '{id}' not found" })
            : Ok(order);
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
        await _hub.NotifyAsync(order.Id, order.ResourceId, "OrderCreated", result.Remaining);

        return CreatedAtAction(nameof(Get), new { id }, order);
    }

    [Authorize(Roles = "admin")]
    [HttpPut("api/orders/{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateOrderRequest req)
    {
        var order = _store.Get(id);

        if (order is null)
            return NotFound(new { error = $"Order '{id}' not found" });

        if (order.Status != "Active")
            return Conflict(new { error = "Order is cancelled" });

        if (req.Quantity <= 0)
            return BadRequest(new { error = "quantity must be greater than 0" });

        var result = await _inventory.AdjustAsync(id, req.Quantity);

        if (!result.Ok)
            return StatusCode(result.HttpStatus, new { error = result.Message });

        order.Quantity = req.Quantity;
        await _hub.NotifyAsync(order.Id, order.ResourceId, "OrderUpdated", result.Remaining);

        return Ok(order);
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("api/orders/{id}")]
    public async Task<IActionResult> Cancel(string id)
    {
        var order = _store.Get(id);

        if (order is null)
            return NotFound(new { error = $"Order '{id}' not found" });

        if (order.Status != "Active")
            return Conflict(new { error = "Order is already cancelled" });

        var result = await _inventory.ReleaseAsync(id);

        if (!result.Ok)
            return StatusCode(result.HttpStatus, new { error = result.Message });

        order.Status = "Cancelled";
        await _hub.NotifyAsync(order.Id, order.ResourceId, "OrderCancelled", result.Remaining);

        return NoContent();
    }

    [Authorize(Roles = "admin")]
    [HttpPost("api/admin/reset")]
    public async Task<IActionResult> Reset()
    {
        try
        {
            await _inventory.ResetAsync();
        }
        catch (RpcException)
        {
            return StatusCode(503, new { error = "Inventory service is unavailable" });
        }

        _store.Clear();
        return Ok(new { message = "Data reset to initial values" });
    }
}