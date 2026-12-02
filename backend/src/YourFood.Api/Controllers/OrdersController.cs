using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using YourFood.Api.Extensions;
using YourFood.Application.DTOs;
using YourFood.Application.Services;

namespace YourFood.Api.Controllers;

[ApiController]
[Route("api/v1/orders")]
[Authorize]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    [HttpPost]
    [Authorize(Roles = "Customer,Admin")]
    public async Task<ActionResult<OrderDto>> Create([FromBody] CreateOrderRequest request, CancellationToken ct)
    {
        var created = await _orderService.CreateOrderAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(GetById), new { orderId = created.Id }, created);
    }

    [HttpGet("{orderId:guid}")]
    public async Task<ActionResult<OrderDto>> GetById(Guid orderId, CancellationToken ct) =>
        Ok(await _orderService.GetOrderAsync(User.GetUserId(), User.GetUserRole(), orderId, ct));

    [HttpGet("my")]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> GetMyOrders([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var items = await _orderService.GetCustomerOrdersAsync(User.GetUserId(), ct);
        Response.Headers["X-Total-Count"] = items.Count.ToString();
        if (page.HasValue && pageSize.HasValue && page > 0 && pageSize > 0)
            return Ok(items.Skip((page.Value - 1) * pageSize.Value).Take(Math.Min(pageSize.Value, 100)).ToList());
        return Ok(items);
    }

    [HttpGet("merchant")]
    [Authorize(Roles = "StoreOwner,Admin")]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> GetMerchantOrders([FromQuery] Guid? storeId, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var items = await _orderService.GetMerchantOrdersAsync(User.GetUserId(), storeId, ct);
        Response.Headers["X-Total-Count"] = items.Count.ToString();
        if (page.HasValue && pageSize.HasValue && page > 0 && pageSize > 0)
            return Ok(items.Skip((page.Value - 1) * pageSize.Value).Take(Math.Min(pageSize.Value, 100)).ToList());
        return Ok(items);
    }

    [HttpPatch("{orderId:guid}/status")]
    public async Task<ActionResult<OrderDto>> TransitionStatus(Guid orderId, [FromBody] TransitionOrderStatusRequest request, CancellationToken ct) =>
        Ok(await _orderService.TransitionOrderAsync(User.GetUserId(), User.GetUserRole(), orderId, request, ct));
}
