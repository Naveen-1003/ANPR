namespace NoPlate.Api.Models;

public class Camera
{
    /// <summary>Business id such as CAM-G1-ENT-01. The Python service sends this id with every capture.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string GateId { get; set; } = "";
    public Gate? Gate { get; set; }
    public MovementDirection Direction { get; set; }
    public string IpAddress { get; set; } = "";
    public CameraConnType ConnType { get; set; } = CameraConnType.RtspStream;
    public CameraStatus Status { get; set; } = CameraStatus.Online;
    public DateTime? LastSeenAt { get; set; }
    /// <summary>Minimum plate-reader confidence (0-100) this camera must reach for an automatic record.</summary>
    public int ConfidenceThreshold { get; set; } = 80;
    public string Notes { get; set; } = "";
    public string? StreamUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
