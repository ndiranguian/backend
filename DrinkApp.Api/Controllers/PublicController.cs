using DrinkApp.Api.Dtos;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace DrinkApp.Api.Controllers;

[ApiController]
[Route("api")]
public class PublicController : ControllerBase
{
    private readonly ShopRules _rules;
    private readonly OrderService _orders;
    private readonly CatalogService _catalog;
    private readonly VisitService _visits;

    public PublicController(ShopRules rules, OrderService orders, CatalogService catalog, VisitService visits)
    { _rules = rules; _orders = orders; _catalog = catalog; _visits = visits; }

    [HttpGet("settings")]
    public SettingsDto Settings() => _rules.ToDto(DateTime.UtcNow);

    [HttpGet("categories")]
    public async Task<List<CategoryDto>> Categories() =>
        (await _catalog.CategoriesAsync()).Select(c => new CategoryDto(c.Id, c.Name, c.Slug)).ToList();

    [HttpGet("products")]
    public Task<List<ProductDto>> Products() => _catalog.PublicProductsAsync();

    // The address carries ?v=<version>, which changes whenever the photo changes, so browsers and the
    // Firebase Hosting cache can keep each version for a year.
    [HttpGet("products/{id:int}/image")]
    public async Task<IActionResult> Image(int id)
    {
        var bytes = await _catalog.GetImageAsync(id);
        if (bytes == null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return File(bytes, "image/jpeg");
    }

    [HttpPost("orders")]
    public async Task<IActionResult> CreateOrder([FromBody] NewOrderRequest req)
    {
        var userId = User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        return StatusCode(201, await _orders.CreateAsync(req, userId));
    }

    [HttpGet("orders/track")]
    [EnableRateLimiting("lookup")]
    public async Task<TrackedOrderDto> Track([FromQuery(Name = "ref")] string? orderRef, [FromQuery] string? phone) =>
        OrderService.ToTracked(await _orders.FindForCustomerAsync(orderRef, phone));

    [HttpPost("orders/{orderRef}/confirm")]
    [EnableRateLimiting("lookup")]
    public async Task<TrackedOrderDto> Confirm(string orderRef, [FromBody] PhoneBody body) =>
        OrderService.ToTracked(await _orders.CustomerConfirmAsync(orderRef, body.Phone));

    [HttpPost("orders/{orderRef}/cancel")]
    [EnableRateLimiting("lookup")]
    public async Task<TrackedOrderDto> Cancel(string orderRef, [FromBody] PhoneBody body) =>
        OrderService.ToTracked(await _orders.CustomerCancelAsync(orderRef, body.Phone));

    [HttpPost("analytics/visit")]
    [EnableRateLimiting("visit")]
    public async Task<IActionResult> Visit([FromBody] VisitRequest? req)
    {
        try
        {
            if (req == null || !Guid.TryParse(req.VisitorId, out var vid)) return NoContent();
            var path = (req.Path ?? "").Split('?', '#')[0].ToLowerInvariant();
            if (path.Length == 0 || path.Length > 200 || !path.StartsWith('/')) return NoContent();
            if (path.StartsWith("/admin") || path.StartsWith("/api")) return NoContent();
            // The referrer is not stored: the dashboard does not use it, and keeping less is safer.
            await _visits.RecordAsync(vid.ToString(), path);
        }
        catch { /* analytics must never break the shop */ }
        return NoContent();
    }
}
