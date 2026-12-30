using System.Security.Claims;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DrinkApp.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = "AdminOnly")]
public class AdminUsersController : ControllerBase
{
    private readonly UserService _users;
    public AdminUsersController(UserService users) => _users = users;

    private string MyId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private static UserRowDto ToRow(AppUser u) =>
        new(u.Id, u.FullName, u.Phone, u.Email, u.Role, u.IsActive, DateTime.SpecifyKind(u.CreatedAt, DateTimeKind.Utc));

    private async Task<AppUser> Find(string id) => await _users.FindByIdAsync(id) ?? throw ApiException.NotFound("User not found");

    [HttpGet]
    public async Task<List<UserRowDto>> List([FromQuery] string? role)
    {
        if (!string.IsNullOrWhiteSpace(role) && !Roles.All.Contains(role)) throw ApiException.BadRequest("Unknown role.");
        return (await _users.ListAsync(role)).Select(ToRow).ToList();
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest req)
    {
        var name = (req.FullName ?? "").Trim();
        var phone = Phone.Normalize(req.Phone);
        if (name.Length is 0 or > 120) throw ApiException.BadRequest("Enter a name.");
        if (phone == null) throw ApiException.BadRequest("Enter a Kenyan phone number, like 0712 345 678.");
        if (req.Role is not (Roles.Staff or Roles.Admin)) throw ApiException.BadRequest("Choose Staff or Admin.");
        if (!UserService.StrongEnough(req.Password)) throw ApiException.BadRequest("Use at least 8 characters with at least one number.");
        return StatusCode(201, ToRow(await _users.CreateAsync(name, phone, null, req.Password!, req.Role)));
    }

    [HttpPost("{id}/role")]
    public async Task<UserRowDto> SetRole(string id, [FromBody] RoleBody body)
    {
        if (body.Role == null || !Roles.All.Contains(body.Role)) throw ApiException.BadRequest("Choose Customer, Staff or Admin.");
        var u = await Find(id);
        if (u.Role == Roles.Admin && body.Role != Roles.Admin)
        {
            if (u.Id == MyId) throw ApiException.Conflict("You cannot remove your own admin access");
            if (u.IsActive && await _users.ActiveAdminCountAsync() <= 1) throw ApiException.Conflict("There must be at least one active admin");
        }
        await _users.SetRoleAsync(u, body.Role);
        u.Role = body.Role;
        return ToRow(u);
    }

    [HttpPost("{id}/active")]
    public async Task<UserRowDto> SetActive(string id, [FromBody] ActiveBody body)
    {
        var u = await Find(id);
        if (!body.IsActive)
        {
            if (u.Id == MyId) throw ApiException.Conflict("You cannot switch off your own account");
            if (u.Role == Roles.Admin && u.IsActive && await _users.ActiveAdminCountAsync() <= 1)
                throw ApiException.Conflict("There must be at least one active admin");
        }
        await _users.SetActiveAsync(u, body.IsActive);
        u.IsActive = body.IsActive;
        return ToRow(u);
    }

    [HttpPost("{id}/password")]
    public async Task<IActionResult> SetPassword(string id, [FromBody] PasswordBody body)
    {
        if (!UserService.StrongEnough(body.NewPassword)) throw ApiException.BadRequest("Use at least 8 characters with at least one number.");
        await _users.SetPasswordAsync(await Find(id), body.NewPassword!);
        return NoContent();
    }
}
