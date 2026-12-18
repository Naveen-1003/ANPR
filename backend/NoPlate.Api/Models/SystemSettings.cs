namespace NoPlate.Api.Models;

/// <summary>Single row table (Id is always 1).</summary>
public class SystemSettings
{
    public int Id { get; set; } = 1;
    public int OcrConfidenceThreshold { get; set; } = 80;
    public int RepeatWindowSeconds { get; set; } = 30;
    public int LongStayHours { get; set; } = 10;
    public int PhotoRetentionDays { get; set; } = 90;
    public string TimeFormat { get; set; } = "12-hour";
}
