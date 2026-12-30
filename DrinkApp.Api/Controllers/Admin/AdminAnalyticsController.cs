using DrinkApp.Api.Dtos;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DrinkApp.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/analytics")]
[Authorize(Policy = "AdminOnly")]
public class AdminAnalyticsController : ControllerBase
{
    private readonly AnalyticsService _analytics;
    public AdminAnalyticsController(AnalyticsService analytics) => _analytics = analytics;

    [HttpGet("summary")]
    public Task<SummaryDto> Summary([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? basis) =>
        _analytics.SummaryAsync(from, to, basis);

    [HttpGet("products")]
    public Task<List<ProductStatsDto>> Products([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? basis) =>
        _analytics.ProductsAsync(from, to, basis);
}
