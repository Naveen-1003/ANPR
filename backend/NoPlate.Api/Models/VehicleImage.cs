namespace NoPlate.Api.Models;

/// <summary>
/// Compressed photo of one vehicle. Kept in its own table (not in the busy history table)
/// so image bytes never slow down list queries. Accessed only through IImageStorage.
/// </summary>
public class VehicleImage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = "image/webp";
    public int SizeBytes { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
