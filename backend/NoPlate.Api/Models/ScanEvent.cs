namespace NoPlate.Api.Models;

/// <summary>One capture received from the Python plate-reading service (one image per vehicle),
/// or created by a guard (manual). The unrecognized-plates queue is simply the Pending rows here.</summary>
public class ScanEvent
{
    public long Id { get; set; }
    public DateTime CapturedAt { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    public string? CameraId { get; set; }
    public Camera? Camera { get; set; }
    public string? GateId { get; set; }
    public string GateName { get; set; } = "";
    public string CameraName { get; set; } = "";
    public MovementDirection Direction { get; set; }

    /// <summary>Plate text exactly as sent by the reader (may be empty / contain '?').</summary>
    public string? PlateRaw { get; set; }
    public string? PlateNormalized { get; set; }
    /// <summary>Reader confidence 0-100.</summary>
    public decimal? Confidence { get; set; }
    public string VehicleStyle { get; set; } = "car";

    public Guid? ImageId { get; set; }
    public VehicleImage? Image { get; set; }

    public RecognitionState State { get; set; }
    public ScanOutcome Outcome { get; set; }
    /// <summary>Human readable explanation shown in the UI ("Blurred image", "Low confidence", ...).</summary>
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "ANPR";    // ANPR | Manual

    // ---- review workflow (only used while State == Unrecognized) ----
    public ReviewStatus? ReviewStatus { get; set; }
    public string? ResolvedPlate { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string? DismissedBy { get; set; }

    public long? SessionId { get; set; }
}
