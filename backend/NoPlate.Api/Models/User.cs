namespace NoPlate.Api.Models;

public class User
{
    public long Id { get; set; }
    public string Username { get; set; } = "";          // stored lower-case, unique
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Security;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}
