using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DrinkApp.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/orders")]
[Authorize(Policy = "StaffOrAdmin")]
public class AdminOrdersController : ControllerBase
{
    private readonly OrderService _orders;
    private readonly FeedService _feed;
    public AdminOrdersController(OrderService orders, FeedService feed) { _orders = orders; _feed = feed; }

    // Polled by every open admin page to find out whether a new order arrived or an order changed.
    [HttpGet("feed")]
    public Task<FeedDto> Feed() => _feed.GetAsync();

    [HttpGet]
    public async Task<List<AdminOrderRowDto>> List([FromQuery] string? status, [FromQuery] string? q, [FromQuery] int take = 100)
    {
        take = Math.Clamp(take, 1, 200);
        if (!string.IsNullOrWhiteSpace(status) && !OrderStatus.All.Contains(status)) throw ApiException.BadRequest("Unknown status.");
        return (await _orders.ListAsync(status, q, take)).Select(OrderService.ToRow).ToList();
    }

    [HttpGet("{id:int}")]
    public async Task<AdminOrderDto> Get(int id) => OrderService.ToAdmin(await _orders.GetAsync(id));

    [HttpPost("{id:int}/quote")]
    public async Task<AdminOrderDto> Quote(int id, [FromBody] QuoteBody body) => OrderService.ToAdmin(await _orders.QuoteAsync(id, body.DeliveryFee));

    [HttpPost("{id:int}/status")]
    public async Task<AdminOrderDto> Status(int id, [FromBody] StatusBody body) => OrderService.ToAdmin(await _orders.SetStatusAsync(id, body.Status));

    [HttpPost("{id:int}/payment")]
    public async Task<AdminOrderDto> Payment(int id, [FromBody] PaymentBody body) => OrderService.ToAdmin(await _orders.SetPaymentAsync(id, body.PaymentStatus));
}
