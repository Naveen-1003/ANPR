using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Models;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>Campus gates. Anyone signed in can read; only Admin can change.</summary>
[ApiController, Route("api/v1/gates"), Authorize]
public class GatesController(AppDbContext db, IActivityLogger audit) : ControllerBase
{
    private static GateDto ToDto(Gate g, int cams) => new(g.Id, g.Name, g.Location, g.Notes, g.IsActive, cams);

    /// <summary>List gates with how many cameras each has.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<GateDto>> List(CancellationToken ct) =>
        await db.Gates.AsNoTracking().OrderBy(g => g.Id).Select(g => new GateDto(g.Id, g.Name, g.Location, g.Notes, g.IsActive, g.Cameras.Count)).ToListAsync(ct);

    /// <summary>Add a gate (Admin). The id (GATE-01, GATE-02...) is generated.</summary>
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<ActionResult<GateDto>> Create(GateRequest req, CancellationToken ct)
    {
        var name = req.Name.Trim();
        if (await db.Gates.AnyAsync(g => g.Name == name, ct)) throw ApiException.Conflict("A gate with this name already exists.");
        var next = (await db.Gates.Select(g => g.Id).ToListAsync(ct)).Select(id => int.TryParse(id.Replace("GATE-", ""), out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        var g = new Gate { Id = $"GATE-{next:D2}", Name = name, Location = req.Location?.Trim() ?? "", Notes = req.Notes?.Trim() ?? "", IsActive = req.Active };
        db.Gates.Add(g);
        audit.Add("Gate change", "Added new gate", g.Name);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(List), ToDto(g, 0));
    }

    /// <summary>Edit a gate (Admin). Cameras keep following the gate when it is renamed.</summary>
    [HttpPut("{id}"), Authorize(Roles = "Admin")]
    public async Task<GateDto> Update(string id, GateRequest req, CancellationToken ct)
    {
        var g = await db.Gates.Include(x => x.Cameras).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("Gate not found.");
        var name = req.Name.Trim();
        if (await db.Gates.AnyAsync(x => x.Name == name && x.Id != id, ct)) throw ApiException.Conflict("A gate with this name already exists.");
        g.Name = name; g.Location = req.Location?.Trim() ?? ""; g.Notes = req.Notes?.Trim() ?? ""; g.IsActive = req.Active;
        audit.Add("Gate change", "Updated gate configuration", g.Name);
        await db.SaveChangesAsync(ct);
        return ToDto(g, g.Cameras.Count);
    }

    /// <summary>Enable / disable a gate (Admin). A disabled gate rejects captures and manual entries.</summary>
    [HttpPost("{id}/toggle-active"), Authorize(Roles = "Admin")]
    public async Task<GateDto> Toggle(string id, CancellationToken ct)
    {
        var g = await db.Gates.Include(x => x.Cameras).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("Gate not found.");
        g.IsActive = !g.IsActive;
        audit.Add("Gate change", g.IsActive ? "Enabled gate" : "Disabled gate", g.Name);
        await db.SaveChangesAsync(ct);
        return ToDto(g, g.Cameras.Count);
    }

    /// <summary>Delete a gate (Admin). Not allowed while cameras are attached.</summary>
    [HttpDelete("{id}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var g = await db.Gates.Include(x => x.Cameras).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("Gate not found.");
        if (g.Cameras.Count > 0) throw ApiException.Conflict("Remove attached cameras before deleting this gate.");
        db.Gates.Remove(g);
        audit.Add("Gate change", "Deleted gate", g.Name);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
