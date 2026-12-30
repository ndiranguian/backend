using System.Security.Claims;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DrinkApp.Api.Controllers;

[ApiController]
[Route("api")]
public class AuthController : ControllerBase
{
    private readonly UserService _users;
    private readonly OrderService _orders;
    public AuthController(UserService users, OrderService orders) { _users = users; _orders = orders; }

    public static MeDto ToMe(AppUser u) => new(u.Id, u.FullName, u.Phone, u.Email, new[] { u.Role });

    private async Task SignInAsync(AppUser u)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id), new(ClaimTypes.Name, u.FullName), new(ClaimTypes.Role, u.Role),
            new("sv", u.SessionVersion.ToString())
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, new AuthenticationProperties { IsPersistent = true });
    }

    [HttpPost("auth/register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        var name = (req.FullName ?? "").Trim();
        var phone = Phone.Normalize(req.Phone);
        if (name.Length is 0 or > 120) throw ApiException.BadRequest("Enter your name.");
        if (phone == null) throw ApiException.BadRequest("Enter a Kenyan phone number, like 0712 345 678.");
        if (!UserService.StrongEnough(req.Password)) throw ApiException.BadRequest("Use at least 8 characters with at least one number.");
        var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
        if (email != null && (email.Length > 200 || !email.Contains('@'))) throw ApiException.BadRequest("Enter a valid email address, or leave it empty.");

        var user = await _users.CreateAsync(name, phone, email, req.Password!, Roles.Customer);
        await SignInAsync(user);
        return StatusCode(201, ToMe(user));
    }

    [HttpPost("auth/login")]
    [EnableRateLimiting("auth")]
    public async Task<MeDto> Login([FromBody] LoginRequest req)
    {
        var phone = Phone.Normalize(req.Phone);
        if (phone == null || string.IsNullOrEmpty(req.Password)) throw new ApiException(401, "Wrong phone number or password");
        var user = await _users.LoginAsync(phone, req.Password);
        await SignInAsync(user);
        return ToMe(user);
    }

    [HttpPost("auth/logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [HttpGet("auth/me")]
    [Authorize]
    public async Task<MeDto> Me()
    {
        var user = await _users.FindByIdAsync(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "") ?? throw new ApiException(401, "Sign in required");
        return ToMe(user);
    }

    [HttpGet("me/orders")]
    [Authorize]
    public async Task<List<TrackedOrderDto>> MyOrders() =>
        (await _orders.ForUserAsync(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "")).Select(OrderService.ToTracked).ToList();
}
