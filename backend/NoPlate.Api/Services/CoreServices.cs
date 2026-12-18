using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.Hubs;
using NoPlate.Api.Models;

namespace NoPlate.Api.Services;

// ----------------------------------------------------------------- settings
public interface ISettingsService
{
    Task<SystemSettings> GetAsync(CancellationToken ct = default);
}

public class SettingsService(AppDbContext db) : ISettingsService
{
    public async Task<SystemSettings> GetAsync(CancellationToken ct = default) =>
        await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new SystemSettings();
}

// ----------------------------------------------------------------- activity log
public interface IActivityLogger
{
    /// <summary>Adds an audit row to the current unit of work (caller saves) using the signed-in user and client IP.</summary>
    void Add(string type, string action, string item, string? username = null);
}

public class ActivityLogger(AppDbContext db, IHttpContextAccessor http) : IActivityLogger
{
    public void Add(string type, string action, string item, string? username = null)
    {
        var ctx = http.HttpContext;
        db.ActivityLogs.Add(new ActivityLog
        {
            Username = username ?? ctx?.User.Username() ?? "System", // login name (not the display name) so one person is one entry
            Type = type, Action = action, Item = item,
            IpAddress = ctx?.Connection.RemoteIpAddress?.ToString() ?? ""
        });
    }
}

// ----------------------------------------------------------------- JWT
public interface ITokenService
{
    (string Token, DateTime ExpiresAt) Create(User user);
}

public class TokenService(IConfiguration config) : ITokenService
{
    public (string Token, DateTime ExpiresAt) Create(User user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var expires = DateTime.UtcNow.AddMinutes(config.GetValue("Jwt:ExpiryMinutes", 600));
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim("display_name", user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        var jwt = new JwtSecurityToken(config["Jwt:Issuer"], config["Jwt:Audience"], claims, expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(jwt), expires);
    }
}

// ----------------------------------------------------------------- live push
public interface ILiveNotifier
{
    Task ScanAsync(long eventId, string outcome);
    Task UnclearChangedAsync();
    Task InsideChangedAsync();
}

public class LiveNotifier(IHubContext<LiveHub> hub) : ILiveNotifier
{
    public Task ScanAsync(long eventId, string outcome) => hub.Clients.All.SendAsync("scan", new { eventId, outcome });
    public Task UnclearChangedAsync() => hub.Clients.All.SendAsync("unclearChanged");
    public Task InsideChangedAsync() => hub.Clients.All.SendAsync("insideChanged");
}
