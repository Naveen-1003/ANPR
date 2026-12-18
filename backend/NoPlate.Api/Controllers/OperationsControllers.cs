using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>Overview page numbers and chart.</summary>
[ApiController, Route("api/v1/dashboard"), Authorize(Roles = "Admin")]
public class DashboardController(IDashboardService svc) : ControllerBase
{
    /// <summary>Totals, inside count, camera status, chart and recent movements. range = today | 7d | 30d.</summary>
    [HttpGet("summary")]
    public Task<DashboardDto> Summary([FromQuery] string range = "today", CancellationToken ct = default) => svc.GetAsync(range, ct);
}

/// <summary>Live Gate Monitoring.</summary>
[ApiController, Route("api/v1/live"), Authorize]
public class LiveController(ILiveService svc) : ControllerBase
{
    /// <summary>Most recent plate-reader captures (newest first). Optional gateId, limit (default 20, max 200).</summary>
    [HttpGet("events")]
    public Task<IReadOnlyList<LiveEventDto>> Events([FromQuery] string? gateId, [FromQuery] int limit = 20, CancellationToken ct = default) => svc.EventsAsync(gateId, limit, ct);
}

/// <summary>Vehicles currently inside the campus.</summary>
[ApiController, Route("api/v1/vehicles/inside"), Authorize]
public class InsideController(IInsideService svc, IMovementService movements) : ControllerBase
{
    /// <summary>Filtered, sorted, paged list + summary (total / long stay / average minutes). Filtering happens in the database.</summary>
    [HttpGet]
    public Task<InsideListResponse> List([FromQuery] InsideQuery q, CancellationToken ct) => svc.ListAsync(q, ct);

    /// <summary>Record a manual exit for a vehicle that is inside (all roles).</summary>
    [HttpPost("{id:long}/exit")]
    public Task<MovementResult> Exit(long id, [FromQuery] string? gateId, CancellationToken ct) => movements.ManualExitAsync(id, gateId, ct);

    /// <summary>Remove a wrongly recorded vehicle from Vehicles Inside (Admin).</summary>
    [HttpDelete("{id:long}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }
}

/// <summary>Entry / Exit History: list, analytics, calendar, export, import.</summary>
[ApiController, Route("api/v1/history"), Authorize]
public class HistoryController(IHistoryService svc) : ControllerBase
{
    /// <summary>Filtered, sorted, paged history (search, from, to, vehicleType, gateId, movement, status, sortBy, sortDir, page, pageSize).</summary>
    [HttpGet]
    public Task<PagedResult<ScanLogDto>> List([FromQuery] HistoryQuery q, CancellationToken ct) => svc.ListAsync(q, ct);

    /// <summary>One history record.</summary>
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ScanLogDto>> Get(long id, CancellationToken ct) => await svc.GetAsync(id, ct) is { } r ? r : NotFound();

    /// <summary>Summary numbers for the Visualise panel, computed in the database for the same filters as the list.</summary>
    [HttpGet("analytics"), Authorize(Roles = "Admin")]
    public Task<HistoryAnalyticsDto> Analytics([FromQuery] HistoryQuery q, CancellationToken ct) => svc.AnalyticsAsync(q, ct);

    /// <summary>Entries / exits per day for one month (calendar view). month = 1-12.</summary>
    [HttpGet("calendar")]
    public Task<IReadOnlyList<CalendarDay>> Calendar([FromQuery] int year, [FromQuery] int month, [FromQuery] string? search, CancellationToken ct) => svc.CalendarAsync(year, month, search, ct);

    /// <summary>The individual entries and exits of one day (date = yyyy-MM-dd, IST).</summary>
    [HttpGet("day")]
    public Task<DayEventsDto> Day([FromQuery] string date, [FromQuery] string? search, CancellationToken ct) => svc.DayAsync(date, search, ct);

    /// <summary>Plate suggestions for search boxes (distinct plates starting with the text).</summary>
    [HttpGet("plates")]
    public Task<IReadOnlyList<string>> Plates([FromQuery] string? prefix, CancellationToken ct) => svc.PlateSuggestionsAsync(prefix, ct);

    /// <summary>Download the filtered history as CSV (Admin). Max 50,000 rows.</summary>
    [HttpGet("export"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Export([FromQuery] HistoryQuery q, CancellationToken ct) =>
        File(await svc.ExportCsvAsync(q, ct), "text/csv; charset=utf-8", $"entry_exit_history_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv");

    /// <summary>Import history rows (Admin). The browser parses the CSV and sends the rows as JSON.</summary>
    [HttpPost("import"), Authorize(Roles = "Admin")]
    public Task<ImportResult> Import(ImportRequest req, CancellationToken ct) => svc.ImportAsync(req, ct);

    /// <summary>Correct the plate / status / notes of a record (Admin).</summary>
    [HttpPut("{id:long}"), Authorize(Roles = "Admin")]
    public Task<ScanLogDto> Update(long id, UpdateScanLogRequest req, CancellationToken ct) => svc.UpdateAsync(id, req, ct);

    /// <summary>Delete a record (Admin).</summary>
    [HttpDelete("{id:long}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }
}

/// <summary>Captures the plate reader could not read. A guard identifies or dismisses them.</summary>
[ApiController, Route("api/v1/unrecognized"), Authorize]
public class UnrecognizedController(IUnclearService svc, IMovementService movements) : ControllerBase
{
    /// <summary>List captures (status = Pending | Resolved | Dismissed, gateId, reason, movement, page, pageSize) + counts per status.</summary>
    [HttpGet]
    public Task<UnrecognizedListResponse> List([FromQuery] UnclearQuery q, CancellationToken ct) => svc.ListAsync(q, ct);

    /// <summary>Counts per status (used for the sidebar badge).</summary>
    [HttpGet("counts")]
    public Task<UnrecognizedCounts> Counts(CancellationToken ct) => svc.CountsAsync(ct);

    /// <summary>Type the plate seen in the photo; the server records the entry or exit.</summary>
    [HttpPost("{id}/identify")]
    public async Task<MovementResult> Identify(string id, IdentifyRequest req, CancellationToken ct) =>
        await movements.IdentifyAsync(ParseId(id), req.Plate, ct);

    /// <summary>Mark a capture as "not a vehicle / ignore".</summary>
    [HttpPost("{id}/dismiss")]
    public async Task<IActionResult> Dismiss(string id, CancellationToken ct) { await movements.DismissAsync(ParseId(id), ct); return NoContent(); }

    private static long ParseId(string id) => Mapping.TryParseCaptureId(id, out var n) ? n : throw ApiException.NotFound("Capture not found.");
}

/// <summary>Manual Entry / Exit typed by a guard or admin.</summary>
[ApiController, Route("api/v1/movements"), Authorize]
public class MovementsController(IMovementService movements) : ControllerBase
{
    /// <summary>Type a plate: if the vehicle is inside it is marked Exit, otherwise Entry.</summary>
    [HttpPost("manual")]
    public Task<MovementResult> Manual(ManualMovementRequest req, CancellationToken ct) => movements.RecordManualAsync(req, ct);

    /// <summary>Preview what a manual submit would do for a plate (Entry or Exit) without changing anything.</summary>
    [HttpGet("manual/preview")]
    public async Task<object> Preview([FromQuery] string plate, [FromServices] AppDbContext db, CancellationToken ct)
    {
        var norm = PlateHelper.Normalize(plate);
        var s = norm.Length == 0 ? null : await db.VehicleSessions.AsNoTracking().Where(x => x.PlateNormalized == norm && x.Status == SessionStatus.StillInside).FirstOrDefaultAsync(ct);
        return new { movement = s is null ? "Entry" : "Exit", insideId = s?.Id, vehicleNumber = s?.PlateNumber ?? PlateHelper.Display(plate), vehicleStyle = s?.VehicleStyle, minutesInside = s?.EnteredAt is null ? (int?)null : Mapping.Minutes(s.EnteredAt.Value, DateTime.UtcNow) };
    }
}

/// <summary>Photos. Requires the JWT, so the browser fetches them as blobs (an img tag cannot send headers).</summary>
[ApiController, Route("api/v1/images"), Authorize]
public class ImagesController(IImageStorage storage) : ControllerBase
{
    /// <summary>The compressed WebP photo of a vehicle.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var img = await storage.GetAsync(id, ct);
        if (img is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400, immutable";   // photos never change
        return File(img.Value.Data, img.Value.ContentType);
    }
}

/// <summary>System settings and the audit log.</summary>
[ApiController, Route("api/v1"), Authorize]
public class SettingsController(AppDbContext db, ISettingsService settingsSvc, IActivityLogger audit) : ControllerBase
{
    /// <summary>Current system rules (confidence, repeat window, long stay, photo retention, time format).</summary>
    [HttpGet("settings")]
    public async Task<SettingsDto> Get(CancellationToken ct) => (await settingsSvc.GetAsync(ct)).ToDto();

    /// <summary>Change the system rules (Admin).</summary>
    [HttpPut("settings"), Authorize(Roles = "Admin")]
    public async Task<SettingsDto> Update(SettingsDto req, CancellationToken ct)
    {
        if (req.TimeFormat is not ("12-hour" or "24-hour")) throw ApiException.BadRequest("Time format must be 12-hour or 24-hour.");
        var s = await db.SystemSettings.FirstOrDefaultAsync(ct);
        if (s is null) { s = new SystemSettings(); db.SystemSettings.Add(s); }
        s.OcrConfidenceThreshold = req.OcrConfidenceThreshold; s.RepeatWindowSeconds = req.RepeatWindowSeconds;
        s.LongStayHours = req.LongStayHours; s.PhotoRetentionDays = req.PhotoRetentionDays; s.TimeFormat = req.TimeFormat;
        audit.Add("Setting change", "Saved system settings", "System Settings");
        await db.SaveChangesAsync(ct);
        return s.ToDto();
    }

    /// <summary>Audit log (Admin): user, type, date = Today | All (or from / to yyyy-MM-dd), page, pageSize.</summary>
    [HttpGet("activity-log"), Authorize(Roles = "Admin")]
    public async Task<PagedResult<ActivityDto>> Log([FromQuery] string? user, [FromQuery] string? type, [FromQuery] string? date,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var q = db.ActivityLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(user) && user != "All") q = q.Where(l => l.Username == user);
        if (!string.IsNullOrWhiteSpace(type) && type != "All") q = q.Where(l => l.Type == type);
        if (string.Equals(date, "Today", StringComparison.OrdinalIgnoreCase)) { var s = TimeHelper.IstDayStartUtc(DateTime.UtcNow); q = q.Where(l => l.At >= s); }
        if (DateTime.TryParse(from, out var f)) { var fu = TimeHelper.IstDateToUtc(f); q = q.Where(l => l.At >= fu); }
        if (DateTime.TryParse(to, out var t)) { var tu = TimeHelper.IstDateToUtc(t.AddDays(1)); q = q.Where(l => l.At < tu); }
        var size = Math.Clamp(pageSize, 1, 200); page = Math.Max(1, page);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(l => l.At).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<ActivityDto>(rows.Select(l => new ActivityDto(l.Id, l.At, l.Username, l.Type, l.Action, l.Item, l.IpAddress)).ToList(), total, page, size);
    }

    /// <summary>Distinct usernames in the audit log (for the filter dropdown) (Admin).</summary>
    [HttpGet("activity-log/users"), Authorize(Roles = "Admin")]
    public async Task<IReadOnlyList<string>> LogUsers(CancellationToken ct) =>
        await db.ActivityLogs.AsNoTracking().Select(l => l.Username).Distinct().OrderBy(x => x).ToListAsync(ct);
}
