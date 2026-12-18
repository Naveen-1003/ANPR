using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>User accounts (Admin only).</summary>
[ApiController, Route("api/v1/users"), Authorize(Roles = "Admin")]
public class UsersController(AppDbContext db, IActivityLogger audit) : ControllerBase
{
    /// <summary>List all users.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<UserDto>> List(CancellationToken ct) =>
        (await db.Users.AsNoTracking().OrderBy(u => u.Username).ToListAsync(ct)).Select(u => u.ToDto()).ToList();

    /// <summary>Create a user with the role Admin or Security.</summary>
    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest req, CancellationToken ct)
    {
        if (!Enum.TryParse<UserRole>(req.Role, true, out var role)) throw ApiException.BadRequest("Role must be Admin or Security.");
        var username = req.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username == username, ct)) throw ApiException.Conflict("That username is already taken.");
        var u = new User { Username = username, DisplayName = req.DisplayName.Trim(), Role = role, PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password) };
        db.Users.Add(u);
        audit.Add("User change", $"Created user ({role})", username);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(List), u.ToDto());
    }

    /// <summary>Change name, role or active state. You cannot disable or demote yourself.</summary>
    [HttpPut("{id:long}")]
    public async Task<UserDto> Update(long id, UpdateUserRequest req, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("User not found.");
        if (!Enum.TryParse<UserRole>(req.Role, true, out var role)) throw ApiException.BadRequest("Role must be Admin or Security.");
        if (u.Id == User.UserId() && (!req.IsActive || role != UserRole.Admin)) throw ApiException.Conflict("You cannot disable or demote your own account.");
        u.DisplayName = req.DisplayName.Trim(); u.Role = role; u.IsActive = req.IsActive;
        audit.Add("User change", "Updated user", u.Username);
        await db.SaveChangesAsync(ct);
        return u.ToDto();
    }

    /// <summary>Set a new password for a user.</summary>
    [HttpPost("{id:long}/reset-password")]
    public async Task<IActionResult> ResetPassword(long id, ResetPasswordRequest req, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("User not found.");
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        audit.Add("User change", "Reset password", u.Username);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Delete a user. You cannot delete your own account or the last active Admin. Activity-log history is kept.</summary>
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("User not found.");
        if (u.Id == User.UserId()) throw ApiException.Conflict("You cannot delete your own account.");
        if (u.Role == UserRole.Admin && u.IsActive && !await db.Users.AnyAsync(x => x.Id != id && x.Role == UserRole.Admin && x.IsActive, ct))
            throw ApiException.Conflict("You cannot delete the last active Admin.");
        db.Users.Remove(u);
        audit.Add("User change", "Deleted user", u.Username);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
