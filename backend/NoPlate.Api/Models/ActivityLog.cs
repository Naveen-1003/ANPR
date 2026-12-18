namespace NoPlate.Api.Models;

public class ActivityLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Username { get; set; } = "System";
    /// <summary>Sign-in, Manual entry, Manual exit, Camera change, Setting change, Gate change, Unrecognized plate, Export, Import, User change</summary>
    public string Type { get; set; } = "";
    public string Action { get; set; } = "";
    public string Item { get; set; } = "";
    public string IpAddress { get; set; } = "";
}
