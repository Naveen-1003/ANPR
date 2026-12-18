using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>Cameras attached to gates (one Entry and one Exit camera per gate).</summary>
[ApiController, Route("api/v1/cameras"), Authorize]
public class CamerasController(AppDbContext db, IActivityLogger audit) : ControllerBase
{
    /// <summary>List cameras. Optional filters: gateId, status (Online/Offline), direction (Entry/Exit), search (name / id / ip).</summary>
    [HttpGet]
    public async Task<IReadOnlyList<CameraDto>> List([FromQuery] string? gateId, [FromQuery] string? status, [FromQuery] string? direction, [FromQuery] string? search, CancellationToken ct)
    {
        var q = db.Cameras.AsNoTracking().Include(c => c.Gate).AsQueryable();
        if (!string.IsNullOrWhiteSpace(gateId) && gateId != "All") q = q.Where(c => c.GateId == gateId);
        if (Enum.TryParse<CameraStatus>(status, true, out var st)) q = q.Where(c => c.Status == st);
        if (Enum.TryParse<MovementDirection>(direction, true, out var dr)) q = q.Where(c => c.Direction == dr);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(s) || c.Id.ToLower().Contains(s) || c.IpAddress.Contains(s));
        }
        return (await q.OrderBy(c => c.GateId).ThenBy(c => c.Direction).ToListAsync(ct)).Select(c => c.ToDto()).ToList();
    }

    /// <summary>Add a camera (Admin). The id (CAM-G1-ENT-01 ...) is generated.</summary>
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<ActionResult<CameraDto>> Create(CameraRequest req, CancellationToken ct)
    {
        var gate = await db.Gates.FirstOrDefaultAsync(g => g.Id == req.GateId, ct) ?? throw ApiException.NotFound("Gate not found.");
        if (!Enum.TryParse<MovementDirection>(req.Direction, true, out var dir)) throw ApiException.BadRequest("Direction must be Entry or Exit.");
        if (await db.Cameras.AnyAsync(c => c.GateId == gate.Id && c.Direction == dir, ct))
            throw ApiException.Conflict($"{gate.Name} already has an {dir.ToString().ToLower()} camera.");
        var gateNo = int.TryParse(gate.Id.Replace("GATE-", ""), out var n) ? n : 0;
        var tag = dir == MovementDirection.Entry ? "ENT" : "EXT";
        var cam = new Camera
        {
            Id = $"CAM-G{gateNo}-{tag}-01", Name = req.Name.Trim(), GateId = gate.Id, Direction = dir, IpAddress = req.Ip.Trim(),
            ConnType = Mapping.ParseConnType(req.ConnType), ConfidenceThreshold = req.Confidence, Notes = req.Notes?.Trim() ?? "", StreamUrl = req.StreamUrl?.Trim()
        };
        if (await db.Cameras.AnyAsync(c => c.Id == cam.Id, ct)) throw ApiException.Conflict($"Camera id {cam.Id} already exists.");
        db.Cameras.Add(cam);
        audit.Add("Camera change", "Added new camera", cam.Id);
        await db.SaveChangesAsync(ct);
        cam.Gate = gate;
        return CreatedAtAction(nameof(List), cam.ToDto());
    }

    /// <summary>Edit a camera (Admin).</summary>
    [HttpPut("{id}"), Authorize(Roles = "Admin")]
    public async Task<CameraDto> Update(string id, CameraRequest req, CancellationToken ct)
    {
        var cam = await db.Cameras.Include(c => c.Gate).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound("Camera not found.");
        var gate = await db.Gates.FirstOrDefaultAsync(g => g.Id == req.GateId, ct) ?? throw ApiException.NotFound("Gate not found.");
        if (!Enum.TryParse<MovementDirection>(req.Direction, true, out var dir)) throw ApiException.BadRequest("Direction must be Entry or Exit.");
        if (await db.Cameras.AnyAsync(c => c.GateId == gate.Id && c.Direction == dir && c.Id != id, ct))
            throw ApiException.Conflict($"{gate.Name} already has an {dir.ToString().ToLower()} camera.");
        cam.Name = req.Name.Trim(); cam.GateId = gate.Id; cam.Gate = gate; cam.Direction = dir; cam.IpAddress = req.Ip.Trim();
        cam.ConnType = Mapping.ParseConnType(req.ConnType); cam.ConfidenceThreshold = req.Confidence; cam.Notes = req.Notes?.Trim() ?? ""; cam.StreamUrl = req.StreamUrl?.Trim();
        audit.Add("Camera change", "Updated camera configuration", cam.Id);
        await db.SaveChangesAsync(ct);
        return cam.ToDto();
    }

    /// <summary>Switch a camera on / off (Admin). A camera that is off is rejected by the capture endpoint.</summary>
    [HttpPost("{id}/power"), Authorize(Roles = "Admin")]
    public async Task<CameraDto> Power(string id, CancellationToken ct)
    {
        var cam = await db.Cameras.Include(c => c.Gate).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound("Camera not found.");
        cam.Status = cam.Status == CameraStatus.Online ? CameraStatus.Offline : CameraStatus.Online;
        if (cam.Status == CameraStatus.Online) cam.LastSeenAt = DateTime.UtcNow;
        audit.Add("Camera change", cam.Status == CameraStatus.Online ? "Turned camera on" : "Turned camera off", cam.Id);
        await db.SaveChangesAsync(ct);
        return cam.ToDto();
    }

    /// <summary>Try to open a TCP connection to the camera (RTSP 554 / ONVIF 80 / HTTPS 443) and report latency (Admin).</summary>
    [HttpPost("{id}/ping"), Authorize(Roles = "Admin")]
    public async Task<PingResult> Ping(string id, CancellationToken ct)
    {
        var cam = await db.Cameras.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound("Camera not found.");
        var port = cam.ConnType switch { CameraConnType.Onvif => 80, CameraConnType.HttpsPush => 443, _ => 554 };
        var host = cam.IpAddress.Split(':')[0];
        var sw = Stopwatch.StartNew();
        bool ok;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(1500);
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, cts.Token);
            ok = true;
        }
        catch { ok = false; }
        audit.Add("Camera change", $"Connection check: {(ok ? "Connected" : "Could not connect")}", cam.Id);
        await db.SaveChangesAsync(ct);
        return new PingResult(ok, ok ? (int)sw.ElapsedMilliseconds : 0);
    }

    /// <summary>Delete a camera (Admin). Past history keeps the camera's name.</summary>
    [HttpDelete("{id}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var cam = await db.Cameras.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound("Camera not found.");
        db.Cameras.Remove(cam);
        audit.Add("Camera change", "Deleted camera", cam.Id);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
