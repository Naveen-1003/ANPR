using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>Sign in and account endpoints.</summary>
[ApiController, Route("api/v1/auth")]
public class AuthController(AppDbContext db, ITokenService tokens, IActivityLogger audit) : ControllerBase
{
    /// <summary>Exchange username + password for a JWT access token.</summary>
    [HttpPost("login"), AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        var username = req.Username.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username, ct);
        // same message for "no such user" and "wrong password" so usernames cannot be guessed
        if (user is null || !user.IsActive || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
        {
            audit.Add("Sign-in", "Failed sign-in attempt", username, username);
            await db.SaveChangesAsync(ct);
            return Unauthorized(new ProblemDetails { Status = 401, Title = "Invalid username or password. Please check your credentials." });
        }
        user.LastLoginAt = DateTime.UtcNow;
        audit.Add("Sign-in", "Signed in", user.Username, user.DisplayName);
        await db.SaveChangesAsync(ct);
        var (token, expires) = tokens.Create(user);
        return new LoginResponse(token, expires, user.ToDto());
    }

    /// <summary>The currently signed-in user (also validates that the token is still good).</summary>
    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
    {
        var id = User.UserId();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsActive, ct);
        return user is null ? Unauthorized() : user.ToDto();
    }

    /// <summary>Change your own password.</summary>
    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        var id = User.UserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw ApiException.NotFound("User not found.");
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword, user.PasswordHash)) throw ApiException.BadRequest("Current password is incorrect.");
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        audit.Add("User change", "Changed own password", user.Username);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
