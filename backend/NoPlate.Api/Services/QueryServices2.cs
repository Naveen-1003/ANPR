using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;

namespace NoPlate.Api.Services;

// ============================================================ vehicles inside
public class InsideQuery
{
    public string? Search { get; set; }
    public string? Band { get; set; }        // all | under1h | 1to10h | over10h  (the 10 h limit is the Long-stay setting)
    public string? GateId { get; set; }
    public string? SortBy { get; set; }      // minutes (default, longest first) | vehicleNumber | enteredAt
    public string? SortDir { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 60;
}

public interface IInsideService { Task<InsideListResponse> ListAsync(InsideQuery q, CancellationToken ct); Task DeleteAsync(long id, CancellationToken ct); }

public class InsideService(AppDbContext db, ISettingsService settingsSvc, IActivityLogger audit) : IInsideService
{
    public async Task<InsideListResponse> ListAsync(InsideQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var settings = await settingsSvc.GetAsync(ct);
        var limitCutoff = now.AddHours(-settings.LongStayHours);
        var oneHour = now.AddHours(-1);

        var all = db.VehicleSessions.AsNoTracking().Where(s => s.Status == SessionStatus.StillInside && s.EnteredAt != null);
        // summary over everything inside (not affected by the filters)
        var total = await all.CountAsync(ct);
        var longStay = await all.CountAsync(s => s.EnteredAt < limitCutoff, ct);
        var avg = total == 0 ? 0 : (int)Math.Round(await all.Select(s => (double)(now - s.EnteredAt!.Value).TotalMinutes).AverageAsync(ct));

        var f = all;
        var term = PlateHelper.Normalize(q.Search);
        if (term.Length > 0) f = f.Where(s => s.PlateNormalized.Contains(term));
        if (!string.IsNullOrWhiteSpace(q.GateId) && q.GateId != "All") f = f.Where(s => s.EntryGateId == q.GateId);
        f = (q.Band ?? "all").ToLowerInvariant() switch
        {
            "under1h" => f.Where(s => s.EnteredAt > oneHour),
            "1to10h" => f.Where(s => s.EnteredAt <= oneHour && s.EnteredAt >= limitCutoff),
            "over10h" => f.Where(s => s.EnteredAt < limitCutoff),
            _ => f
        };

        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        f = (q.SortBy ?? "minutes").ToLowerInvariant() switch
        {
            "vehiclenumber" => desc ? f.OrderByDescending(s => s.PlateNormalized) : f.OrderBy(s => s.PlateNormalized),
            "enteredat" => desc ? f.OrderByDescending(s => s.EnteredAt) : f.OrderBy(s => s.EnteredAt),
            _ => q.SortDir?.ToLowerInvariant() == "asc" ? f.OrderByDescending(s => s.EnteredAt) : f.OrderBy(s => s.EnteredAt) // longest inside = earliest entry
        };

        var size = Math.Clamp(q.PageSize, 1, 200); var page = Math.Max(1, q.Page);
        var matched = await f.CountAsync(ct);
        var rows = await f.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var items = rows.Select(s =>
        {
            var mins = Mapping.Minutes(s.EnteredAt!.Value, now);
            return new VehicleInsideDto(s.Id, s.PlateNumber, s.EnteredAt!.Value, s.EntryGateName, s.EntryCameraName, mins, s.IsManual,
                s.VehicleStyle, Mapping.ImageUrl(s.EntryImageId), mins > settings.LongStayHours * 60);
        }).ToList();
        return new InsideListResponse(items, matched, page, size, new InsideSummary(total, longStay, avg));
    }

    public async Task DeleteAsync(long id, CancellationToken ct)
    {
        var s = await db.VehicleSessions.FirstOrDefaultAsync(x => x.Id == id && x.Status == SessionStatus.StillInside, ct)
                ?? throw ApiException.NotFound("Vehicle not found among vehicles inside.");
        db.VehicleSessions.Remove(s);
        audit.Add("Manual exit", $"Removed {s.PlateNumber} from Vehicles Inside", s.PlateNumber);
        await db.SaveChangesAsync(ct);
    }
}

// ============================================================ unclear plates
public class UnclearQuery
{
    public string? Status { get; set; } = "Pending";   // Pending | Resolved | Dismissed
    public string? GateId { get; set; }
    public string? Reason { get; set; }
    public string? Movement { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 30;
}

public interface IUnclearService { Task<UnrecognizedListResponse> ListAsync(UnclearQuery q, CancellationToken ct); Task<UnrecognizedCounts> CountsAsync(CancellationToken ct); }

public class UnclearService(AppDbContext db) : IUnclearService
{
    public async Task<UnrecognizedCounts> CountsAsync(CancellationToken ct)
    {
        var g = await db.ScanEvents.AsNoTracking().Where(e => e.State == RecognitionState.Unrecognized)
            .GroupBy(e => e.ReviewStatus).Select(x => new { S = x.Key, N = x.Count() }).ToListAsync(ct);
        int N(ReviewStatus s) => g.FirstOrDefault(x => x.S == s)?.N ?? 0;
        return new UnrecognizedCounts(N(ReviewStatus.Pending), N(ReviewStatus.Resolved), N(ReviewStatus.Dismissed));
    }

    public async Task<UnrecognizedListResponse> ListAsync(UnclearQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var f = db.ScanEvents.AsNoTracking().Where(e => e.State == RecognitionState.Unrecognized);
        if (Enum.TryParse<ReviewStatus>(q.Status, true, out var st)) f = f.Where(e => e.ReviewStatus == st);
        if (!string.IsNullOrWhiteSpace(q.GateId) && q.GateId != "All") f = f.Where(e => e.GateId == q.GateId);
        if (!string.IsNullOrWhiteSpace(q.Reason) && q.Reason != "All") f = f.Where(e => e.Reason == q.Reason);
        if (Enum.TryParse<MovementDirection>(q.Movement, true, out var dir)) f = f.Where(e => e.Direction == dir);

        var size = Math.Clamp(q.PageSize, 1, 100); var page = Math.Max(1, q.Page);
        var total = await f.CountAsync(ct);
        var rows = await f.OrderByDescending(e => e.CapturedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var items = rows.Select(e => new UnrecognizedDto(Mapping.CaptureId(e.Id), e.CapturedAt, Mapping.Minutes(e.CapturedAt, now), e.GateName, e.CameraName,
            e.Direction.ToString(), e.Confidence, e.Reason, e.PlateRaw ?? "", e.VehicleStyle, (e.ReviewStatus ?? ReviewStatus.Pending).ToString(),
            e.ResolvedPlate, e.ResolvedBy, e.DismissedBy, Mapping.ImageUrl(e.ImageId))).ToList();
        return new UnrecognizedListResponse(items, total, page, size, await CountsAsync(ct));
    }
}

// ============================================================ live monitoring
public interface ILiveService { Task<IReadOnlyList<LiveEventDto>> EventsAsync(string? gateId, int limit, CancellationToken ct); }

public class LiveService(AppDbContext db) : ILiveService
{
    public async Task<IReadOnlyList<LiveEventDto>> EventsAsync(string? gateId, int limit, CancellationToken ct)
    {
        var q = db.ScanEvents.AsNoTracking().Where(e => e.Source == "ANPR" && e.Outcome != ScanOutcome.DuplicateIgnored);
        if (!string.IsNullOrWhiteSpace(gateId) && gateId != "All") q = q.Where(e => e.GateId == gateId);
        var rows = await q.OrderByDescending(e => e.CapturedAt).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        return rows.Select(e =>
        {
            var ok = e.Outcome is ScanOutcome.EntryRecorded or ScanOutcome.ExitRecorded;
            var resolved = e.ResolvedPlate ?? e.PlateRaw ?? "Unreadable";
            return new LiveEventDto(e.Id, e.State == RecognitionState.Recognized ? (e.PlateNormalized is null ? resolved : PlateHelper.Pretty(e.PlateNormalized)) : resolved,
                e.CapturedAt, e.GateName, e.CameraName, e.Direction.ToString(), e.Confidence, ok ? "Recorded" : "Needs review",
                e.Reason, e.VehicleStyle, Mapping.ImageUrl(e.ImageId));
        }).ToList();
    }
}

// ============================================================ dashboard
public interface IDashboardService { Task<DashboardDto> GetAsync(string range, CancellationToken ct); }

public class DashboardService(AppDbContext db, ISettingsService settingsSvc) : IDashboardService
{
    public async Task<DashboardDto> GetAsync(string range, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var settings = await settingsSvc.GetAsync(ct);
        var r = (range ?? "today").ToLowerInvariant();
        var todayStart = TimeHelper.IstDayStartUtc(now);
        var days = r switch { "7d" => 7, "30d" => 30, _ => 1 };
        var start = todayStart.AddDays(-(days - 1));
        var end = todayStart.AddDays(1);

        var sessions = db.VehicleSessions.AsNoTracking();
        var entriesQ = sessions.Where(s => s.EnteredAt >= start && s.EnteredAt < end);
        var exitsQ = sessions.Where(s => s.LeftAt >= start && s.LeftAt < end);
        var totalEntries = await entriesQ.CountAsync(ct);
        var totalExits = await exitsQ.CountAsync(ct);

        List<string> labels = []; List<int> entries = [], exits = [];
        if (days == 1)
        {
            var eh = await entriesQ.GroupBy(s => s.EnteredAt!.Value.AddMinutes(330).Hour).Select(g => new { K = g.Key, N = g.Count() }).ToListAsync(ct);
            var xh = await exitsQ.GroupBy(s => s.LeftAt!.Value.AddMinutes(330).Hour).Select(g => new { K = g.Key, N = g.Count() }).ToListAsync(ct);
            var nowHour = TimeHelper.ToIst(now).Hour;
            for (var h = 0; h <= Math.Max(nowHour, 8); h++)
            {
                labels.Add(h == 0 ? "12 AM" : h < 12 ? $"{h} AM" : h == 12 ? "12 PM" : $"{h - 12} PM");
                entries.Add(eh.FirstOrDefault(x => x.K == h)?.N ?? 0);
                exits.Add(xh.FirstOrDefault(x => x.K == h)?.N ?? 0);
            }
        }
        else
        {
            var ed = await entriesQ.GroupBy(s => s.EnteredAt!.Value.AddMinutes(330).Date).Select(g => new { K = g.Key, N = g.Count() }).ToListAsync(ct);
            var xd = await exitsQ.GroupBy(s => s.LeftAt!.Value.AddMinutes(330).Date).Select(g => new { K = g.Key, N = g.Count() }).ToListAsync(ct);
            for (var i = 0; i < days; i++)
            {
                var d = TimeHelper.ToIst(start).Date.AddDays(i);
                labels.Add(d.ToString(days == 7 ? "ddd d" : "d MMM", CultureInfo.InvariantCulture));
                entries.Add(ed.FirstOrDefault(x => x.K == d)?.N ?? 0);
                exits.Add(xd.FirstOrDefault(x => x.K == d)?.N ?? 0);
            }
        }

        var inside = sessions.Where(s => s.Status == SessionStatus.StillInside);
        var insideCount = await inside.CountAsync(ct);
        var cutoff = now.AddHours(-settings.LongStayHours);
        var longStay = await inside.CountAsync(s => s.EnteredAt < cutoff, ct);
        var camTotal = await db.Cameras.CountAsync(ct);
        var camOnline = await db.Cameras.CountAsync(c => c.Status == CameraStatus.Online, ct);
        var pending = await db.ScanEvents.CountAsync(e => e.State == RecognitionState.Unrecognized && e.ReviewStatus == ReviewStatus.Pending, ct);

        var recentIn = await sessions.Where(s => s.EnteredAt != null).OrderByDescending(s => s.EnteredAt).Take(10)
            .Select(s => new RecentMovement(s.PlateNumber, s.EnteredAt!.Value, s.EntryGateName)).ToListAsync(ct);
        var recentOut = await sessions.Where(s => s.LeftAt != null).OrderByDescending(s => s.LeftAt).Take(10)
            .Select(s => new RecentMovement(s.PlateNumber, s.LeftAt!.Value, s.ExitGateName)).ToListAsync(ct);

        return new DashboardDto(r, totalEntries, totalExits, insideCount, longStay, camOnline, camTotal, pending, settings.LongStayHours,
            new ChartData(labels, entries, exits), recentIn, recentOut);
    }
}
