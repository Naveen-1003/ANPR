using NoPlate.Api.DTOs;
using NoPlate.Api.Models;

namespace NoPlate.Api.Helpers;

/// <summary>Conversions between database values and the labels the Angular frontend uses.</summary>
public static class Mapping
{
    public static readonly string[] Reasons = ["Blurred image", "Low confidence", "Glare", "Plate partly hidden", "No plate found"];

    public static string ConnTypeLabel(CameraConnType t) => t switch
    {
        CameraConnType.Onvif => "ONVIF",
        CameraConnType.HttpsPush => "HTTPS Push",
        _ => "RTSP Stream"
    };

    public static CameraConnType ParseConnType(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "onvif" => CameraConnType.Onvif,
        "https push" or "httpspush" or "https_push" => CameraConnType.HttpsPush,
        _ => CameraConnType.RtspStream
    };

    /// <summary>Frontend vehicle filter groups: sedan/suv count as car, truck as lorry, pickup as van.</summary>
    public static string[] StylesForType(string type) => type.ToLowerInvariant() switch
    {
        "car" => ["car", "sedan", "suv"],
        "lorry" => ["lorry", "truck"],
        "van" => ["van", "pickup"],
        var other => [other]
    };

    public static readonly HashSet<string> ValidStyles = ["car", "sedan", "suv", "bike", "auto", "van", "bus", "lorry", "truck", "pickup"];

    public static string NormalizeStyle(string? s)
    {
        var v = (s ?? "").Trim().ToLowerInvariant();
        v = v switch { "motorcycle" or "motorbike" or "two-wheeler" or "scooter" or "2w" => "bike", "rickshaw" or "auto-rickshaw" => "auto", _ => v };
        return ValidStyles.Contains(v) ? v : "car";
    }

    public static string DirectionLabel(MovementDirection d) => d.ToString();

    public static string RecordId(long id) => $"REC-{id}";
    public static string CaptureId(long id) => $"UNR-{id:D4}";
    public static bool TryParseCaptureId(string s, out long id)
    {
        var digits = new string((s ?? "").Where(char.IsDigit).ToArray());
        return long.TryParse(digits, out id);
    }

    public static string? ImageUrl(Guid? id) => id is null ? null : $"/api/v1/images/{id}";

    public static string StatusLabel(SessionStatus status, bool isManual) => status switch
    {
        SessionStatus.Completed => "Completed",
        SessionStatus.NeedsReview => "Needs review",
        _ => isManual ? "Manual entry" : "Still inside"
    };

    public static int Minutes(DateTime from, DateTime to) => Math.Max(0, (int)Math.Round((to - from).TotalMinutes, MidpointRounding.AwayFromZero));

    public static CameraDto ToDto(this Camera c) => new(c.Id, c.Name, c.GateId, c.Gate?.Name ?? "", c.Direction.ToString(), c.IpAddress,
        ConnTypeLabel(c.ConnType), c.Status.ToString(), c.LastSeenAt, c.ConfidenceThreshold, c.Notes, c.StreamUrl);

    public static UserDto ToDto(this User u) => new(u.Id, u.Username, u.DisplayName, u.Role.ToString().ToLowerInvariant(), u.IsActive, u.LastLoginAt);

    public static SettingsDto ToDto(this SystemSettings s) => new(s.OcrConfidenceThreshold, s.RepeatWindowSeconds, s.LongStayHours, s.PhotoRetentionDays, s.TimeFormat);
}
