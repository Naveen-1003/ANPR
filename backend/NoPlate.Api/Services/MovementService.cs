using Microsoft.EntityFrameworkCore;
using Npgsql;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.DTOs;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;

namespace NoPlate.Api.Services;

public record IngestInput(string? CameraId, string? CameraIp, string? PlateNumber, decimal? Confidence,
    DateTime? CapturedAt, string? VehicleType, string? Reason, byte[] Image);

public interface IMovementService
{
    Task<IngestResponse> IngestAsync(IngestInput input, CancellationToken ct);
    Task<MovementResult> RecordManualAsync(ManualMovementRequest req, CancellationToken ct);
    Task<MovementResult> ManualExitAsync(long sessionId, string? gateId, CancellationToken ct);
    Task<MovementResult> IdentifyAsync(long captureId, string plate, CancellationToken ct);
    Task DismissAsync(long captureId, CancellationToken ct);
    Task HeartbeatAsync(string cameraId, CancellationToken ct);
}

/// <summary>
/// The brain of the system: turns captures (from the Python service) and guard actions (manual entry / exit,
/// identify an unclear plate) into vehicle sessions. Every change for one plate is serialised with a
/// PostgreSQL advisory lock and protected by a unique index, so two simultaneous reads can never
/// produce two "inside" rows for the same vehicle.
/// </summary>
public class MovementService(AppDbContext db, ISettingsService settingsSvc, IImageStorage images, IActivityLogger audit,
    ILiveNotifier notifier, IHttpContextAccessor http, ILogger<MovementService> log) : IMovementService
{
    private string Actor => http.HttpContext?.User.Name() ?? "System";
    private bool ActorIsAdmin => http.HttpContext?.User.IsAdmin() ?? false;

    // ===================================================================== Python service
    public async Task<IngestResponse> IngestAsync(IngestInput i, CancellationToken ct)
    {
        var camera = await FindCameraAsync(i, ct);
        if (!camera.Gate!.IsActive) throw ApiException.Conflict($"Gate '{camera.Gate.Name}' is disabled.");
        if (camera.Status == CameraStatus.Offline) throw ApiException.Conflict($"Camera '{camera.Id}' is switched off in the dashboard.");

        var settings = await settingsSvc.GetAsync(ct);
        var now = DateTime.UtcNow;
        var capturedAt = i.CapturedAt is null ? now : DateTime.SpecifyKind(i.CapturedAt.Value.ToUniversalTime(), DateTimeKind.Utc);
        if (capturedAt > now.AddMinutes(5)) capturedAt = now;      // reader clock ahead: trust the server clock

        byte[] webp; string contentType; int w, h;
        try { (webp, contentType, w, h) = ImageProcessor.Compress(i.Image); }
        catch (InvalidImageException ex) { throw ApiException.BadRequest(ex.Message); }

        var confidence = NormalizeConfidence(i.Confidence);
        var norm = PlateHelper.Normalize(i.PlateNumber);
        var style = Mapping.NormalizeStyle(i.VehicleType);
        var threshold = camera.ConfidenceThreshold;

        string? unclearReason = null;
        // '?', '*', '#', '_' are what plate readers print for characters they could not read
        var hasUnreadableChars = (i.PlateNumber ?? "").IndexOfAny(['?', '*', '#', '_']) >= 0;
        if (norm.Length == 0) unclearReason = "No plate found";
        else if (hasUnreadableChars || !PlateHelper.LooksLikePlate(norm)) unclearReason = Mapping.Reasons.Contains(i.Reason ?? "") ? i.Reason : "Plate partly hidden";
        else if (confidence is not null && confidence < threshold) unclearReason = Mapping.Reasons.Contains(i.Reason ?? "") && i.Reason != "No plate found" ? i.Reason : "Low confidence";

        var ev = new ScanEvent
        {
            CapturedAt = capturedAt, CameraId = camera.Id, GateId = camera.GateId, GateName = camera.Gate.Name,
            CameraName = camera.Name, Direction = camera.Direction, PlateRaw = string.IsNullOrWhiteSpace(i.PlateNumber) ? null : PlateHelper.Display(i.PlateNumber),
            PlateNormalized = norm.Length == 0 ? null : norm, Confidence = confidence, VehicleStyle = style, Source = "ANPR"
        };
        camera.LastSeenAt = now;
        camera.Status = CameraStatus.Online;

        // ---------- unreadable / low confidence: park it for a guard ----------
        if (unclearReason is not null)
        {
            ev.State = RecognitionState.Unrecognized;
            ev.Outcome = ScanOutcome.NeedsIdentification;
            ev.Reason = unclearReason;
            ev.ReviewStatus = ReviewStatus.Pending;
            ev.ImageId = images.Stage(webp, contentType, w, h);
            db.ScanEvents.Add(ev);
            await db.SaveChangesAsync(ct);
            await notifier.ScanAsync(ev.Id, ev.Outcome.ToString());
            await notifier.UnclearChangedAsync();
            return new IngestResponse(ev.Id, ev.Outcome.ToString(), false, ev.PlateRaw, null, $"Saved for manual identification ({unclearReason}).");
        }

        // ---------- readable plate: pair it ----------
        ev.State = RecognitionState.Recognized;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await LockPlateAsync(norm, ct);
            var ctx = new MoveCtx(camera.Direction, norm, style, capturedAt, camera.GateId, camera.Gate.Name, camera.Id, camera.Name,
                Manual: false, AddedBy: "ANPR camera", Notes: "", Image: () => images.Stage(webp, contentType, w, h), ev.Confidence);
            var r = await ApplyAsync(ctx, settings, ct);
            ev.Outcome = r.Outcome;
            ev.Reason = r.Message;
            ev.SessionId = r.Session?.Id;
            if (r.Outcome != ScanOutcome.DuplicateIgnored) ev.ImageId = r.ImageId;
            db.ScanEvents.Add(ev);
            await db.SaveChangesAsync(ct);
            if (r.Session is not null) { ev.SessionId = r.Session.Id; await db.SaveChangesAsync(ct); }
            await tx.CommitAsync(ct);
            await notifier.ScanAsync(ev.Id, ev.Outcome.ToString());
            if (r.Outcome is ScanOutcome.EntryRecorded or ScanOutcome.ExitRecorded or ScanOutcome.UnmatchedExit) await notifier.InsideChangedAsync();
            return new IngestResponse(ev.Id, ev.Outcome.ToString(), true, PlateHelper.Pretty(norm), r.Session?.Id, r.Message);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            log.LogWarning("Concurrent duplicate entry for {Plate} was blocked by the unique index", norm);
            throw ApiException.Conflict("This vehicle is already recorded as inside.");
        }
    }

    public async Task HeartbeatAsync(string cameraId, CancellationToken ct)
    {
        var cam = await db.Cameras.FirstOrDefaultAsync(c => c.Id == cameraId, ct) ?? throw ApiException.NotFound($"Unknown camera '{cameraId}'.");
        cam.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    // ===================================================================== guards: manual entry / exit
    public async Task<MovementResult> RecordManualAsync(ManualMovementRequest req, CancellationToken ct)
    {
        var norm = PlateHelper.Normalize(req.VehicleNumber);
        if (!PlateHelper.LooksLikePlate(norm)) throw ApiException.BadRequest("Enter a valid vehicle number, e.g. TN 09 AB 5678.");
        var gate = await db.Gates.AsNoTracking().FirstOrDefaultAsync(g => g.Id == req.GateId, ct) ?? throw ApiException.NotFound("Gate not found.");
        if (!gate.IsActive) throw ApiException.Conflict($"Gate '{gate.Name}' is disabled.");
        var settings = await settingsSvc.GetAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockPlateAsync(norm, ct);
        var inside = await db.VehicleSessions.AnyAsync(s => s.PlateNormalized == norm && s.Status == SessionStatus.StillInside, ct);
        var dir = inside ? MovementDirection.Exit : MovementDirection.Entry;
        var notes = string.IsNullOrWhiteSpace(req.Notes) ? (inside ? $"Exit recorded by {(ActorIsAdmin ? "admin" : "security")}" : "Added manually") : req.Notes.Trim();
        var ctx = new MoveCtx(dir, norm, Mapping.NormalizeStyle(req.VehicleStyle), DateTime.UtcNow, gate.Id, gate.Name, null, "Manual (no camera)",
            Manual: true, AddedBy: Actor, Notes: notes, Image: null, null);
        var r = await ApplyAsync(ctx, settings, ct);
        audit.Add(inside ? "Manual exit" : "Manual entry", inside ? $"Marked manual exit for {PlateHelper.Pretty(norm)}" : $"Recorded manual entry for {PlateHelper.Pretty(norm)}", PlateHelper.Pretty(norm));
        await Commit(tx, ct);
        await notifier.InsideChangedAsync();
        return new MovementResult(dir.ToString(), PlateHelper.Pretty(norm), r.Session!.Id);
    }

    public async Task<MovementResult> ManualExitAsync(long sessionId, string? gateId, CancellationToken ct)
    {
        var s = await db.VehicleSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sessionId && x.Status == SessionStatus.StillInside, ct)
                ?? throw ApiException.NotFound("This vehicle is not marked as inside.");
        var gate = gateId is null ? null : await db.Gates.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gateId, ct);
        var settings = await settingsSvc.GetAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockPlateAsync(s.PlateNormalized, ct);
        var ctx = new MoveCtx(MovementDirection.Exit, s.PlateNormalized, s.VehicleStyle, DateTime.UtcNow, gate?.Id ?? s.EntryGateId, gate?.Name ?? s.EntryGateName,
            null, "Manual (no camera)", true, Actor, $"Exit recorded by {(ActorIsAdmin ? "admin" : "security")}", null, null);
        var r = await ApplyAsync(ctx, settings, ct);
        audit.Add("Manual exit", $"Recorded exit for {s.PlateNumber}", s.PlateNumber);
        await Commit(tx, ct);
        await notifier.InsideChangedAsync();
        return new MovementResult("Exit", s.PlateNumber, r.Session!.Id);
    }

    // ===================================================================== guards: unclear plates
    public async Task<MovementResult> IdentifyAsync(long captureId, string plate, CancellationToken ct)
    {
        var norm = PlateHelper.Normalize(plate);
        if (!PlateHelper.LooksLikePlate(norm)) throw ApiException.BadRequest("Enter a valid vehicle number, e.g. TN 09 AB 5678.");
        var settings = await settingsSvc.GetAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ev = await db.ScanEvents.FirstOrDefaultAsync(e => e.Id == captureId && e.State == RecognitionState.Unrecognized, ct)
                 ?? throw ApiException.NotFound("Capture not found.");
        if (ev.ReviewStatus != ReviewStatus.Pending) throw ApiException.Conflict("This capture was already handled.");
        await LockPlateAsync(norm, ct);

        var inside = await db.VehicleSessions.AnyAsync(s => s.PlateNormalized == norm && s.Status == SessionStatus.StillInside, ct);
        var pretty = PlateHelper.Pretty(norm);
        if (ev.Direction == MovementDirection.Entry && inside) throw ApiException.Conflict($"{pretty} is already inside. Verify the number.");
        if (ev.Direction == MovementDirection.Exit && !inside) throw ApiException.Conflict($"{pretty} is not currently inside, so an exit cannot be recorded.");

        var ctx = new MoveCtx(ev.Direction, norm, ev.VehicleStyle, ev.CapturedAt, ev.GateId, ev.GateName, ev.CameraId, ev.CameraName,
            Manual: false, AddedBy: Actor, Notes: $"Identified manually from capture {Mapping.CaptureId(ev.Id)}", Image: () => ev.ImageId ?? Guid.Empty, null,
            SkipChecks: true);
        var r = await ApplyAsync(ctx, settings, ct);

        ev.ReviewStatus = ReviewStatus.Resolved;
        ev.ResolvedPlate = pretty; ev.ResolvedBy = Actor; ev.ResolvedAt = DateTime.UtcNow; ev.SessionId = r.Session?.Id;
        ev.PlateNormalized = norm;
        audit.Add("Unrecognized plate", $"Identified capture as {pretty} ({ev.Direction})", Mapping.CaptureId(ev.Id));
        await Commit(tx, ct);
        await notifier.UnclearChangedAsync();
        await notifier.InsideChangedAsync();
        return new MovementResult(ev.Direction.ToString(), pretty, r.Session!.Id);
    }

    public async Task DismissAsync(long captureId, CancellationToken ct)
    {
        var ev = await db.ScanEvents.FirstOrDefaultAsync(e => e.Id == captureId && e.State == RecognitionState.Unrecognized, ct)
                 ?? throw ApiException.NotFound("Capture not found.");
        if (ev.ReviewStatus != ReviewStatus.Pending) throw ApiException.Conflict("This capture was already handled.");
        ev.ReviewStatus = ReviewStatus.Dismissed;
        ev.DismissedBy = Actor;
        ev.ResolvedAt = DateTime.UtcNow;
        audit.Add("Unrecognized plate", "Dismissed capture", Mapping.CaptureId(ev.Id));
        await db.SaveChangesAsync(ct);
        await notifier.UnclearChangedAsync();
    }

    // ===================================================================== shared pairing logic
    private record MoveCtx(MovementDirection Direction, string Norm, string Style, DateTime At, string? GateId, string GateName,
        string? CameraId, string CameraName, bool Manual, string AddedBy, string Notes, Func<Guid>? Image, decimal? Confidence,
        bool SkipChecks = false);

    private record MoveResult(ScanOutcome Outcome, VehicleSession? Session, Guid? ImageId, string Message);

    private async Task<MoveResult> ApplyAsync(MoveCtx c, SystemSettings settings, CancellationToken ct)
    {
        var pretty = PlateHelper.Pretty(c.Norm);
        var window = TimeSpan.FromSeconds(settings.RepeatWindowSeconds);
        var inside = await db.VehicleSessions.FirstOrDefaultAsync(s => s.PlateNormalized == c.Norm && s.Status == SessionStatus.StillInside, ct);

        if (c.Direction == MovementDirection.Entry)
        {
            if (inside is not null && !c.SkipChecks)
            {
                if (c.At - (inside.EnteredAt ?? c.At) <= window)
                    return new MoveResult(ScanOutcome.DuplicateIgnored, inside, null, "Same vehicle read again within the repeat window; ignored.");
                return new MoveResult(ScanOutcome.AlreadyInside, inside, c.Image?.Invoke(), "Entry seen for a vehicle already recorded as inside; please check.");
            }
            if (inside is not null) throw ApiException.Conflict($"{pretty} is already inside.");
            var img = c.Image?.Invoke();
            var s = new VehicleSession
            {
                PlateNumber = pretty, PlateNormalized = c.Norm, VehicleStyle = c.Style, EnteredAt = c.At,
                EntryGateId = c.GateId, EntryGateName = c.GateName, EntryCameraId = c.CameraId, EntryCameraName = c.CameraName,
                EntryImageId = img == Guid.Empty ? null : img, Status = SessionStatus.StillInside, IsManual = c.Manual, AddedBy = c.AddedBy, Notes = c.Notes
            };
            db.VehicleSessions.Add(s);
            await db.SaveChangesAsync(ct);          // need the id
            return new MoveResult(c.Manual ? ScanOutcome.ManualEntry : ScanOutcome.EntryRecorded, s, s.EntryImageId, c.Manual ? "Manual entry recorded." : "Entry recorded.");
        }

        // ---- exit ----
        if (inside is not null)
        {
            var img = c.Image?.Invoke();
            inside.LeftAt = c.At;
            inside.DurationMinutes = Mapping.Minutes(inside.EnteredAt ?? c.At, c.At);
            inside.ExitGateId = c.GateId; inside.ExitGateName = c.GateName;
            inside.ExitCameraId = c.CameraId; inside.ExitCameraName = c.CameraName;
            inside.ExitImageId = img == Guid.Empty ? null : img;
            inside.Status = SessionStatus.Completed;
            if (c.Manual) { inside.IsManual = true; inside.AddedBy = c.AddedBy; }
            if (!string.IsNullOrWhiteSpace(c.Notes) && (c.Manual || c.SkipChecks)) inside.Notes = c.Notes;
            await db.SaveChangesAsync(ct);
            return new MoveResult(c.Manual ? ScanOutcome.ManualExit : ScanOutcome.ExitRecorded, inside, inside.ExitImageId, c.Manual ? "Manual exit recorded." : "Exit recorded.");
        }

        // exit for a vehicle that is not inside
        var since = c.At - window;
        var repeat = !c.SkipChecks && await db.ScanEvents.AnyAsync(e => e.PlateNormalized == c.Norm && e.Direction == MovementDirection.Exit
            && e.CapturedAt >= since && e.CapturedAt <= c.At && (e.Outcome == ScanOutcome.ExitRecorded || e.Outcome == ScanOutcome.UnmatchedExit), ct);
        if (repeat) return new MoveResult(ScanOutcome.DuplicateIgnored, null, null, "Same vehicle read again within the repeat window; ignored.");
        if (c.Manual) throw ApiException.Conflict($"{pretty} is not currently inside, so an exit cannot be recorded.");

        var img2 = c.Image?.Invoke();
        var orphan = new VehicleSession
        {
            PlateNumber = pretty, PlateNormalized = c.Norm, VehicleStyle = c.Style, LeftAt = c.At,
            ExitGateId = c.GateId, ExitGateName = c.GateName, ExitCameraId = c.CameraId, ExitCameraName = c.CameraName,
            ExitImageId = img2 == Guid.Empty ? null : img2, Status = SessionStatus.NeedsReview, AddedBy = c.AddedBy,
            Notes = "Exit seen but no matching entry was recorded."
        };
        db.VehicleSessions.Add(orphan);
        await db.SaveChangesAsync(ct);
        return new MoveResult(ScanOutcome.UnmatchedExit, orphan, orphan.ExitImageId, "Exit seen but the vehicle was not recorded as inside; saved for review.");
    }

    // ===================================================================== helpers
    private async Task<Camera> FindCameraAsync(IngestInput i, CancellationToken ct)
    {
        IQueryable<Camera> q = db.Cameras.Include(c => c.Gate);
        if (!string.IsNullOrWhiteSpace(i.CameraId)) q = q.Where(c => c.Id == i.CameraId);
        else if (!string.IsNullOrWhiteSpace(i.CameraIp)) q = q.Where(c => c.IpAddress == i.CameraIp);
        else throw ApiException.BadRequest("Send either cameraId or cameraIp.");
        return await q.FirstOrDefaultAsync(ct) ?? throw ApiException.NotFound("Unknown camera. Register it under Camera Management first.");
    }

    private static decimal? NormalizeConfidence(decimal? c) => c is null ? null : Math.Clamp(c <= 1m ? c.Value * 100m : c.Value, 0m, 100m);

    private Task LockPlateAsync(string norm, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({norm}))", ct);

    private async Task Commit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        { throw ApiException.Conflict("This vehicle is already recorded as inside."); }
    }
}
