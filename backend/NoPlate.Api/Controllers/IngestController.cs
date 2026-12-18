using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using NoPlate.Api.Auth;
using NoPlate.Api.DTOs;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>
/// Endpoints for the Python plate-reading service. Authenticated with the header X-Api-Key (not a user JWT).
/// </summary>
[ApiController, Route("api/v1/ingest"), Authorize(AuthenticationSchemes = ApiKeyAuthenticationHandler.Scheme)]
public class IngestController(IMovementService movements) : ControllerBase
{
    public const long MaxImageBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Send ONE vehicle capture (multipart/form-data): image (file, JPEG/PNG/WebP, max 10 MB), cameraId (or cameraIp),
    /// plateNumber (empty if unreadable), confidence (0-100 or 0-1), capturedAt (ISO 8601, optional),
    /// vehicleType (car/bike/auto/van/bus/lorry, optional), reason (optional hint when unreadable).
    /// The direction (entry / exit) comes from the registered camera.
    /// </summary>
    [HttpPost("vehicle")]
    [RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
    public async Task<ActionResult<IngestResponse>> Vehicle([FromForm] IngestForm form, CancellationToken ct)
    {
        if (form.Image is null || form.Image.Length == 0) throw ApiException.BadRequest("image is required.");
        if (form.Image.Length > MaxImageBytes) throw ApiException.BadRequest("image is larger than 10 MB.");
        using var ms = new MemoryStream((int)form.Image.Length);
        await form.Image.CopyToAsync(ms, ct);
        var result = await movements.IngestAsync(new IngestInput(form.CameraId, form.CameraIp, form.PlateNumber, form.Confidence,
            form.CapturedAt, form.VehicleType, form.Reason, ms.ToArray()), ct);
        return Ok(result);
    }

    /// <summary>Optional keep-alive so the dashboard knows a camera pipeline is running.</summary>
    [HttpPost("heartbeat")]
    public async Task<IActionResult> Heartbeat(HeartbeatRequest req, CancellationToken ct) { await movements.HeartbeatAsync(req.CameraId, ct); return NoContent(); }
}

public class IngestForm
{
    public IFormFile? Image { get; set; }
    public string? CameraId { get; set; }
    public string? CameraIp { get; set; }
    public string? PlateNumber { get; set; }
    public decimal? Confidence { get; set; }
    public DateTime? CapturedAt { get; set; }
    public string? VehicleType { get; set; }
    public string? Reason { get; set; }
}
