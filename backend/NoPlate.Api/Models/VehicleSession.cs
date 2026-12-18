namespace NoPlate.Api.Models;

/// <summary>
/// One visit of one vehicle: an entry and (later) an exit. "Vehicles inside" = rows with
/// Status == StillInside. "Entry / Exit History" = every row.
/// Gate / camera names are copied here so history stays readable if a gate or camera is later deleted.
/// </summary>
public class VehicleSession
{
    public long Id { get; set; }
    public string PlateNumber { get; set; } = "";        // display form, e.g. TN 09 AB 5678
    public string PlateNormalized { get; set; } = "";    // TN09AB5678
    public string VehicleStyle { get; set; } = "car";

    public DateTime? EnteredAt { get; set; }
    public DateTime? LeftAt { get; set; }
    public int? DurationMinutes { get; set; }            // set when the visit is closed

    public string? EntryGateId { get; set; }
    public string EntryGateName { get; set; } = "";
    public string? EntryCameraId { get; set; }
    public string EntryCameraName { get; set; } = "";
    public string? ExitGateId { get; set; }
    public string ExitGateName { get; set; } = "";
    public string? ExitCameraId { get; set; }
    public string ExitCameraName { get; set; } = "";

    public Guid? EntryImageId { get; set; }
    public Guid? ExitImageId { get; set; }

    public SessionStatus Status { get; set; }
    public bool IsManual { get; set; }
    public string AddedBy { get; set; } = "System";
    public string Notes { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
