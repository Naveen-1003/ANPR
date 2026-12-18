using System.Security.Claims;

namespace NoPlate.Api.Auth;

public static class CurrentUser
{
    public static string Name(this ClaimsPrincipal p) => p.FindFirstValue("display_name") ?? p.Identity?.Name ?? "System";
    public static string Username(this ClaimsPrincipal p) => p.FindFirstValue(ClaimTypes.Name) ?? "system";
    public static long? UserId(this ClaimsPrincipal p) => long.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public static bool IsAdmin(this ClaimsPrincipal p) => p.IsInRole("Admin");
}
