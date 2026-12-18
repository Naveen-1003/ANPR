using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;

namespace NoPlate.Api.Services;

/// <summary>Filter / sort / page options shared by the History list, analytics, calendar and CSV export.</summary>
public class HistoryQuery
{
    public string? Search { get; set; }                 // partial plate, any spacing
    public string? From { get; set; }                   // yyyy-MM-dd (IST day, inclusive)
    public string? To { get; set; }                     // yyyy-MM-dd (IST day, inclusive)
    public string? VehicleType { get; set; }            // car | bike | auto | van | bus | lorry
    public string? GateId { get; set; }
    public string? Movement { get; set; }               // All | Entry | Exit
    public string? Status { get; set; }                 // Completed | Still inside | Needs review | Manual entry
    public string? SortBy { get; set; }                 // enteredAt | leftAt | vehicleNumber | entryGate | exitGate | totalTimeMinutes | status
    public string? SortDir { get; set; }                // asc | desc
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public interface IHistoryService
{
    Task<PagedResult<ScanLogDto>> ListAsync(HistoryQuery q, CancellationToken ct);
    Task<ScanLogDto?> GetAsync(long id, CancellationToken ct);
    Task<HistoryAnalyticsDto> AnalyticsAsync(HistoryQuery q, CancellationToken ct);
    Task<IReadOnlyList<CalendarDay>> CalendarAsync(int year, int month, string? search, CancellationToken ct);
    Task<DayEventsDto> DayAsync(string date, string? search, CancellationToken ct);
    Task<byte[]> ExportCsvAsync(HistoryQuery q, CancellationToken ct);
    Task<ImportResult> ImportAsync(ImportRequest req, CancellationToken ct);
    Task<ScanLogDto> UpdateAsync(long id, UpdateScanLogRequest req, CancellationToken ct);
    Task DeleteAsync(long id, CancellationToken ct);
    Task<IReadOnlyList<string>> PlateSuggestionsAsync(string? prefix, CancellationToken ct);
}

public class HistoryService(AppDbContext db, ISettingsService settingsSvc, IActivityLogger audit) : IHistoryService
{
    public const int MaxPageSize = 200;
    public const int MaxExportRows = 50_000;

    // ---------------------------------------------------------------- filtering (all done in SQL)
    public static IQueryable<VehicleSession> Apply(IQueryable<VehicleSession> src, HistoryQuery q)
    {
        var s = PlateHelper.Normalize(q.Search);
        if (s.Length > 0) src = src.Where(x => x.PlateNormalized.Contains(s));

        if (TryDate(q.From, out var from)) { var f = TimeHelper.IstDateToUtc(from); src = src.Where(x => (x.EnteredAt ?? x.LeftAt) >= f); }
        if (TryDate(q.To, out var to)) { var t = TimeHelper.IstDateToUtc(to.AddDays(1)); src = src.Where(x => (x.EnteredAt ?? x.LeftAt) < t); }

        if (!string.IsNullOrWhiteSpace(q.VehicleType) && !q.VehicleType.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var styles = Mapping.StylesForType(q.VehicleType);
            src = src.Where(x => styles.Contains(x.VehicleStyle));
        }
        if (!string.IsNullOrWhiteSpace(q.GateId) && !q.GateId.Equals("All", StringComparison.OrdinalIgnoreCase))
            src = src.Where(x => x.EntryGateId == q.GateId || x.ExitGateId == q.GateId);

        if (string.Equals(q.Movement, "Entry", StringComparison.OrdinalIgnoreCase)) src = src.Where(x => x.EnteredAt != null);
        else if (string.Equals(q.Movement, "Exit", StringComparison.OrdinalIgnoreCase)) src = src.Where(x => x.LeftAt != null);

        switch ((q.Status ?? "").Trim().ToLowerInvariant())
        {
            case "completed": src = src.Where(x => x.Status == SessionStatus.Completed); break;
            case "still inside": src = src.Where(x => x.Status == SessionStatus.StillInside && !x.IsManual); break;
            case "manual entry": src = src.Where(x => x.Status == SessionStatus.StillInside && x.IsManual); break;
            case "needs review": src = src.Where(x => x.Status == SessionStatus.NeedsReview); break;
        }
        return src;
    }

    private static bool TryDate(string? s, out DateTime d) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private static IQueryable<VehicleSession> Sort(IQueryable<VehicleSession> src, HistoryQuery q, DateTime now)
    {
        var desc = !string.Equals(q.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        Expression<Func<VehicleSession, object?>> key = (q.SortBy ?? "enteredAt").ToLowerInvariant() switch
        {
            "leftat" => x => x.LeftAt,
            "vehiclenumber" => x => x.PlateNormalized,
            "entrygate" => x => x.EntryGateName,
            "exitgate" => x => x.ExitGateName,
            "status" => x => x.Status,
            "totaltimeminutes" => x => x.DurationMinutes ?? (x.EnteredAt == null ? 0 : (int)(now - x.EnteredAt.Value).TotalMinutes),
            _ => x => x.EnteredAt ?? x.LeftAt
        };
        var ordered = desc ? src.OrderByDescending(key) : src.OrderBy(key);
        return ordered.ThenByDescending(x => x.Id);
    }

    private static ScanLogDto ToDto(VehicleSession s, DateTime now) => new(
        s.Id, Mapping.RecordId(s.Id), s.PlateNumber, s.EnteredAt, s.LeftAt,
        s.EntryGateName, s.EntryCameraName, s.ExitGateName, s.ExitCameraName,
        s.DurationMinutes ?? (s.EnteredAt is null ? 0 : Mapping.Minutes(s.EnteredAt.Value, now)),
        Mapping.StatusLabel(s.Status, s.IsManual), Mapping.ImageUrl(s.EntryImageId), Mapping.ImageUrl(s.ExitImageId),
        s.IsManual, s.AddedBy, s.Notes, s.VehicleStyle);

    public async Task<PagedResult<ScanLogDto>> ListAsync(HistoryQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var size = Math.Clamp(q.PageSize, 1, MaxPageSize);
        var page = Math.Max(1, q.Page);
        var filtered = Apply(db.VehicleSessions.AsNoTracking(), q);
        var total = await filtered.CountAsync(ct);
        var rows = await Sort(filtered, q, now).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<ScanLogDto>(rows.Select(r => ToDto(r, now)).ToList(), total, page, size);
    }

    public async Task<ScanLogDto?> GetAsync(long id, CancellationToken ct)
    {
        var s = await db.VehicleSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return s is null ? null : ToDto(s, DateTime.UtcNow);
    }

    // ---------------------------------------------------------------- analytics (aggregated in SQL)
    public async Task<HistoryAnalyticsDto> AnalyticsAsync(HistoryQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var settings = await settingsSvc.GetAsync(ct);
        var rows = Apply(db.VehicleSessions.AsNoTracking(), q);

        var total = await rows.CountAsync(ct);
        var unique = await rows.Select(x => x.PlateNormalized).Distinct().CountAsync(ct);
        var stillInside = await rows.CountAsync(x => x.Status == SessionStatus.StillInside, ct);
        var manual = await rows.CountAsync(x => x.IsManual, ct);
        var avg = total == 0 ? 0 : (int)Math.Round(await rows.Where(x => x.DurationMinutes != null).Select(x => (double?)x.DurationMinutes).AverageAsync(ct) ?? 0);

        var limit = settings.LongStayHours * 60;
        // a visit counts as long when it was closed after the limit, or is still inside beyond it
        var overstayCutoff = now.AddMinutes(-limit);
        var overstay = await rows.CountAsync(x => (x.DurationMinutes != null && x.DurationMinutes > limit) ||
                                                  (x.DurationMinutes == null && x.EnteredAt != null && x.EnteredAt < overstayCutoff), ct);
        var quick = await rows.CountAsync(x => x.DurationMinutes != null && x.DurationMinutes < 60, ct);
        var half = await rows.CountAsync(x => x.DurationMinutes >= 60 && x.DurationMinutes < 240, ct);
        var full = await rows.CountAsync(x => x.DurationMinutes >= 240 && x.DurationMinutes <= limit, ct);
        int Pct(int n) => total == 0 ? 0 : (int)Math.Round(100.0 * n / total);

        var hourGroups = await rows.Where(x => x.EnteredAt != null)
            .GroupBy(x => x.EnteredAt!.Value.AddMinutes(330).Hour).Select(g => new { Hour = g.Key, N = g.Count() }).ToListAsync(ct);
        var hist = new int[24];
        foreach (var g in hourGroups) hist[g.Hour] = g.N;
        var peak = hourGroups.OrderByDescending(g => g.N).FirstOrDefault();

        var top = await rows.GroupBy(x => x.PlateNumber).Select(g => new { Name = g.Key, N = g.Count() })
            .OrderByDescending(g => g.N).ThenBy(g => g.Name).Take(4).ToListAsync(ct);

        var entries = await rows.Where(x => x.EnteredAt != null).GroupBy(x => x.EnteredAt!.Value.AddMinutes(330).Date)
            .Select(g => new { D = g.Key, N = g.Count() }).ToListAsync(ct);
        var exits = await rows.Where(x => x.LeftAt != null).GroupBy(x => x.LeftAt!.Value.AddMinutes(330).Date)
            .Select(g => new { D = g.Key, N = g.Count() }).ToListAsync(ct);
        var days = entries.Select(e => e.D).Union(exits.Select(e => e.D)).OrderBy(d => d)
            .Select(d => new DailyCount(d.ToString("yyyy-MM-dd"), entries.FirstOrDefault(e => e.D == d)?.N ?? 0, exits.FirstOrDefault(e => e.D == d)?.N ?? 0)).ToList();

        return new HistoryAnalyticsDto(total, unique, avg, stillInside, overstay, peak?.Hour, peak?.N ?? 0, hist,
            [new("quick", "Quick drop-off (< 1 hr)", quick, Pct(quick)),
             new("half", "Half-day (1 – 4 hrs)", half, Pct(half)),
             new("full", $"Full college day (4 – {settings.LongStayHours} hrs)", full, Pct(full)),
             new("long", $"Long stay / Overnight (> {settings.LongStayHours} hrs)", overstay, Pct(overstay))],
            manual, total == 0 ? 100 : (int)Math.Round(100.0 * (total - manual) / total),
            top.Select(t => new NameCount(t.Name, t.N)).ToList(), days);
    }

    // ---------------------------------------------------------------- calendar
    public async Task<IReadOnlyList<CalendarDay>> CalendarAsync(int year, int month, string? search, CancellationToken ct)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2100) throw ApiException.BadRequest("Invalid month.");
        var start = TimeHelper.IstDateToUtc(new DateTime(year, month, 1));
        var end = TimeHelper.IstDateToUtc(new DateTime(year, month, 1).AddMonths(1));
        var s = PlateHelper.Normalize(search);
        var q = db.VehicleSessions.AsNoTracking();
        if (s.Length > 0) q = q.Where(x => x.PlateNormalized.Contains(s));

        var entries = await q.Where(x => x.EnteredAt >= start && x.EnteredAt < end)
            .GroupBy(x => x.EnteredAt!.Value.AddMinutes(330).Date).Select(g => new { D = g.Key, N = g.Count() }).ToListAsync(ct);
        var exits = await q.Where(x => x.LeftAt >= start && x.LeftAt < end)
            .GroupBy(x => x.LeftAt!.Value.AddMinutes(330).Date).Select(g => new { D = g.Key, N = g.Count() }).ToListAsync(ct);
        return entries.Select(e => e.D).Union(exits.Select(e => e.D)).OrderBy(d => d)
            .Select(d => new CalendarDay(d.ToString("yyyy-MM-dd"), entries.FirstOrDefault(e => e.D == d)?.N ?? 0, exits.FirstOrDefault(e => e.D == d)?.N ?? 0)).ToList();
    }

    public async Task<DayEventsDto> DayAsync(string date, string? search, CancellationToken ct)
    {
        if (!TryDate(date, out var d)) throw ApiException.BadRequest("Date must be yyyy-MM-dd.");
        var start = TimeHelper.IstDateToUtc(d);
        var end = TimeHelper.IstDateToUtc(d.AddDays(1));
        var s = PlateHelper.Normalize(search);
        var q = db.VehicleSessions.AsNoTracking();
        if (s.Length > 0) q = q.Where(x => x.PlateNormalized.Contains(s));

        var entries = await q.Where(x => x.EnteredAt >= start && x.EnteredAt < end).OrderBy(x => x.EnteredAt).Take(500)
            .Select(x => new CalendarEvent("Entry", x.EnteredAt!.Value, x.PlateNumber)).ToListAsync(ct);
        var exits = await q.Where(x => x.LeftAt >= start && x.LeftAt < end).OrderBy(x => x.LeftAt).Take(500)
            .Select(x => new CalendarEvent("Exit", x.LeftAt!.Value, x.PlateNumber)).ToListAsync(ct);
        return new DayEventsDto(d.ToString("yyyy-MM-dd"), entries.Concat(exits).OrderBy(e => e.Time).ToList());
    }

    public async Task<IReadOnlyList<string>> PlateSuggestionsAsync(string? prefix, CancellationToken ct)
    {
        var s = PlateHelper.Normalize(prefix);
        var q = db.VehicleSessions.AsNoTracking().AsQueryable();
        if (s.Length > 0) q = q.Where(x => x.PlateNormalized.StartsWith(s));
        return await q.Select(x => x.PlateNumber).Distinct().OrderBy(x => x).Take(20).ToListAsync(ct);
    }

    // ---------------------------------------------------------------- export / import
    private static readonly string[] CsvHeaders =
    [
        "Record ID", "Vehicle number", "Entered at (IST)", "Left at (IST)", "Entry gate", "Entry camera", "Exit gate", "Exit camera",
        "Total time inside", "Total minutes", "Status", "Entry photo", "Exit photo", "Manual entry", "Added by", "Notes"
    ];
    private const string IstFormat = "dd MMM yyyy, hh:mm tt";

    public async Task<byte[]> ExportCsvAsync(HistoryQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await Sort(Apply(db.VehicleSessions.AsNoTracking(), q), q, now).Take(MaxExportRows).ToListAsync(ct);
        var sb = new StringBuilder("﻿");
        sb.AppendLine(string.Join(',', CsvHeaders.Select(Csv)));
        foreach (var r in rows)
        {
            var mins = r.DurationMinutes ?? (r.EnteredAt is null ? 0 : Mapping.Minutes(r.EnteredAt.Value, now));
            sb.AppendLine(string.Join(',', new[]
            {
                Mapping.RecordId(r.Id), r.PlateNumber, Ist(r.EnteredAt), r.LeftAt is null ? "Still inside" : Ist(r.LeftAt),
                r.EntryGateName, r.EntryCameraName, r.ExitGateName.Length == 0 ? "-" : r.ExitGateName, r.ExitCameraName.Length == 0 ? "-" : r.ExitCameraName,
                $"{mins / 60} h {mins % 60} m", mins.ToString(), Mapping.StatusLabel(r.Status, r.IsManual),
                r.EntryImageId is null ? "-" : "available", r.ExitImageId is null ? "-" : "available",
                r.IsManual ? "Yes" : "No", r.AddedBy, r.Notes
            }.Select(Csv)));
        }
        audit.Add("Export", $"Exported {rows.Count} history records to CSV", "Entry / Exit History");
        await db.SaveChangesAsync(ct);
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string Ist(DateTime? utc) => utc is null ? "-" : TimeHelper.ToIst(utc.Value).ToString(IstFormat, CultureInfo.InvariantCulture).ToUpperInvariant().Replace("AM", "AM").Replace("PM", "PM");
    private static string Csv(string? v) { v ??= ""; return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v; }

    private static DateTime? ParseIst(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s is "-" or "Still inside") return null;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var iso) && s.Contains('T')) return DateTime.SpecifyKind(iso, DateTimeKind.Utc);
        if (DateTime.TryParseExact(s.Trim(), ["dd MMM yyyy, hh:mm tt", "dd MMM yyyy, h:mm tt", "d MMM yyyy, h:mm tt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var ist))
            return DateTime.SpecifyKind(ist - TimeHelper.IstOffset, DateTimeKind.Utc);
        return null;
    }

    public async Task<ImportResult> ImportAsync(ImportRequest req, CancellationToken ct)
    {
        if (req.Records is null || req.Records.Count == 0) throw ApiException.BadRequest("No records to import.");
        if (req.Records.Count > 5000) throw ApiException.BadRequest("Import at most 5,000 rows at a time.");
        var gates = await db.Gates.AsNoTracking().ToListAsync(ct);
        var inside = (await db.VehicleSessions.Where(s => s.Status == SessionStatus.StillInside).Select(s => s.PlateNormalized).ToListAsync(ct)).ToHashSet();
        var errors = new List<string>(); int imported = 0, skipped = 0, row = 0;

        foreach (var r in req.Records)
        {
            row++;
            var norm = PlateHelper.Normalize(r.VehicleNumber);
            if (!PlateHelper.LooksLikePlate(norm)) { errors.Add($"Row {row}: invalid vehicle number '{r.VehicleNumber}'."); skipped++; continue; }
            var entered = ParseIst(r.EnteredAt); var left = ParseIst(r.LeftAt);
            if (entered is null && left is null) { errors.Add($"Row {row}: no valid entry or exit time."); skipped++; continue; }
            if (entered is not null && left is not null && left < entered) { errors.Add($"Row {row}: exit is before entry."); skipped++; continue; }
            var stillInside = left is null;
            if (stillInside && !inside.Add(norm)) { errors.Add($"Row {row}: {PlateHelper.Pretty(norm)} is already inside."); skipped++; continue; }
            if (await db.VehicleSessions.AnyAsync(s => s.PlateNormalized == norm && s.EnteredAt == entered && s.LeftAt == left, ct)) { errors.Add($"Row {row}: already exists, skipped."); skipped++; continue; }

            var entryGate = gates.FirstOrDefault(g => g.Name.Equals(r.EntryGate, StringComparison.OrdinalIgnoreCase));
            var exitGate = gates.FirstOrDefault(g => g.Name.Equals(r.ExitGate, StringComparison.OrdinalIgnoreCase));
            db.VehicleSessions.Add(new VehicleSession
            {
                PlateNumber = PlateHelper.Pretty(norm), PlateNormalized = norm, VehicleStyle = Mapping.NormalizeStyle(r.VehicleStyle),
                EnteredAt = entered, LeftAt = left, DurationMinutes = entered is not null && left is not null ? Mapping.Minutes(entered.Value, left.Value) : null,
                EntryGateId = entryGate?.Id, EntryGateName = entryGate?.Name ?? r.EntryGate ?? "", EntryCameraName = "Imported",
                ExitGateId = exitGate?.Id, ExitGateName = exitGate?.Name ?? (left is null ? "" : r.ExitGate ?? ""), ExitCameraName = left is null ? "" : "Imported",
                Status = stillInside ? SessionStatus.StillInside : (entered is null ? SessionStatus.NeedsReview : SessionStatus.Completed),
                IsManual = true, AddedBy = "CSV import", Notes = r.Notes ?? "Imported from CSV"
            });
            imported++;
        }
        audit.Add("Import", $"Imported {imported} CSV records into History", "Import CSV");
        await db.SaveChangesAsync(ct);
        return new ImportResult(imported, skipped, errors.Take(50).ToList());
    }

    // ---------------------------------------------------------------- admin edits
    public async Task<ScanLogDto> UpdateAsync(long id, UpdateScanLogRequest req, CancellationToken ct)
    {
        var s = await db.VehicleSessions.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("Record not found.");
        var norm = PlateHelper.Normalize(req.VehicleNumber);
        if (!PlateHelper.LooksLikePlate(norm)) throw ApiException.BadRequest("Enter a valid vehicle number.");
        if (s.Status == SessionStatus.StillInside && norm != s.PlateNormalized &&
            await db.VehicleSessions.AnyAsync(x => x.PlateNormalized == norm && x.Status == SessionStatus.StillInside, ct))
            throw ApiException.Conflict($"{PlateHelper.Pretty(norm)} is already inside.");
        var newStatus = req.Status.Trim().ToLowerInvariant();
        s.PlateNumber = PlateHelper.Pretty(norm); s.PlateNormalized = norm;
        s.Notes = req.Notes?.Trim() ?? s.Notes;
        // only allow status changes that keep the data consistent
        if (newStatus == "needs review") s.Status = s.Status == SessionStatus.StillInside ? s.Status : SessionStatus.NeedsReview;
        else if (newStatus == "completed" && s.LeftAt is not null) s.Status = SessionStatus.Completed;
        audit.Add("Manual entry", $"Edited history record {Mapping.RecordId(s.Id)}", s.PlateNumber);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw ApiException.Conflict("Could not save: this vehicle is already inside."); }
        return ToDto(s, DateTime.UtcNow);
    }

    public async Task DeleteAsync(long id, CancellationToken ct)
    {
        var s = await db.VehicleSessions.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiException.NotFound("Record not found.");
        db.VehicleSessions.Remove(s);
        audit.Add("Manual exit", $"Deleted history record {Mapping.RecordId(s.Id)}", s.PlateNumber);
        await db.SaveChangesAsync(ct);
    }
}
