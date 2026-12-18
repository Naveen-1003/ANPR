using System.ComponentModel.DataAnnotations;

namespace NoPlate.Api.DTOs;

// ============================ common ============================
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

// ============================ auth / users ============================
public record LoginRequest([Required] string Username, [Required] string Password);
public record UserDto(long Id, string Username, string DisplayName, string Role, bool IsActive, DateTime? LastLoginAt);
public record LoginResponse(string AccessToken, DateTime ExpiresAt, UserDto User);
public record ChangePasswordRequest([Required] string CurrentPassword, [Required, MinLength(6)] string NewPassword);
public record CreateUserRequest(
    [Required, StringLength(60, MinimumLength = 3)] string Username,
    [Required, StringLength(100)] string DisplayName,
    [Required, MinLength(6)] string Password,
    [Required] string Role);
public record UpdateUserRequest([Required, StringLength(100)] string DisplayName, [Required] string Role, bool IsActive);
public record ResetPasswordRequest([Required, MinLength(6)] string NewPassword);

// ============================ gates / cameras ============================
public record GateDto(string Id, string Name, string Location, string Notes, bool Active, int CameraCount);
public record GateRequest([Required, StringLength(100)] string Name, string? Location, string? Notes, bool Active = true);

public record CameraDto(string Id, string Name, string GateId, string Gate, string Direction, string Ip, string ConnType,
    string Status, DateTime? LastSeenAt, int Confidence, string Notes, string? StreamUrl);
public record CameraRequest(
    [Required, StringLength(120)] string Name,
    [Required] string GateId,
    [Required] string Direction,        // Entry | Exit
    [Required, StringLength(100)] string Ip,
    string? ConnType,                   // "RTSP Stream" | "ONVIF" | "HTTPS Push"
    [Range(0, 100)] int Confidence = 80,
    string? Notes = null,
    string? StreamUrl = null);
public record PingResult(bool Connected, int LatencyMs);

// ============================ live / inside / history ============================
public record LiveEventDto(long Id, string VehicleNumber, DateTime Time, string Gate, string Camera, string Movement,
    decimal? Confidence, string Status, string Reason, string VehicleStyle, string? ImageUrl);

public record VehicleInsideDto(long Id, string VehicleNumber, DateTime EnteredAt, string EntryGate, string EntryCamera,
    int MinutesInside, bool ManualEntry, string VehicleStyle, string? ImageUrl, bool IsLongStay);
public record InsideSummary(int Total, int LongStay, int AverageMinutes);
public record InsideListResponse(IReadOnlyList<VehicleInsideDto> Items, int Total, int Page, int PageSize, InsideSummary Summary);

public record ScanLogDto(long Id, string RecordId, string VehicleNumber, DateTime? EnteredAt, DateTime? LeftAt,
    string EntryGate, string EntryCamera, string ExitGate, string ExitCamera, int TotalTimeMinutes, string Status,
    string? EntryImageUrl, string? ExitImageUrl, bool ManualEntry, string AddedBy, string Notes, string VehicleStyle);
public record UpdateScanLogRequest([Required, StringLength(20)] string VehicleNumber, [Required] string Status, string? Notes);

public record NameCount(string Name, int Count);
public record DurationBand(string Key, string Label, int Count, int Percent);
public record DailyCount(string Date, int Entries, int Exits);
public record HistoryAnalyticsDto(int Total, int UniqueVehicles, int AverageMinutes, int StillInside, int OverstayCount,
    int? PeakHour, int PeakHourCount, int[] HoursHistogram, IReadOnlyList<DurationBand> DurationBands,
    int ManualCount, int AutoPercent, IReadOnlyList<NameCount> TopPlates, IReadOnlyList<DailyCount> Daily);
public record CalendarDay(string Date, int Entries, int Exits);
public record CalendarEvent(string Type, DateTime Time, string VehicleNumber);
public record DayEventsDto(string Date, IReadOnlyList<CalendarEvent> Events);

public record ImportRow(string VehicleNumber, string? EnteredAt, string? LeftAt, string? EntryGate, string? ExitGate,
    string? Status, string? Notes, string? VehicleStyle);
public record ImportRequest(List<ImportRow> Records);
public record ImportResult(int Imported, int Skipped, IReadOnlyList<string> Errors);

// ============================ unclear plates / manual ============================
public record UnrecognizedDto(string Id, DateTime Time, int MinutesAgo, string Gate, string Camera, string Direction,
    decimal? Confidence, string Reason, string Guess, string Style, string Status, string? ResolvedPlate,
    string? ResolvedBy, string? DismissedBy, string? ImageUrl);
public record UnrecognizedCounts(int Pending, int Resolved, int Dismissed);
public record UnrecognizedListResponse(IReadOnlyList<UnrecognizedDto> Items, int Total, int Page, int PageSize, UnrecognizedCounts Counts);
public record IdentifyRequest([Required, StringLength(20)] string Plate);
public record ManualMovementRequest([Required, StringLength(20)] string VehicleNumber, string? VehicleStyle, [Required] string GateId, string? Notes);
public record MovementResult(string Movement, string VehicleNumber, long SessionId);

// ============================ dashboard / settings / log ============================
public record ChartData(IReadOnlyList<string> Labels, IReadOnlyList<int> Entries, IReadOnlyList<int> Exits);
public record RecentMovement(string VehicleNumber, DateTime Time, string Gate);
public record DashboardDto(string Range, int TotalEntries, int TotalExits, int InsideCount, int LongStayCount, int CamerasOnline,
    int CamerasTotal, int PendingUnclear, int LongStayHours, ChartData Chart,
    IReadOnlyList<RecentMovement> RecentEntries, IReadOnlyList<RecentMovement> RecentExits);

public record SettingsDto(
    [Range(1, 100)] int OcrConfidenceThreshold,
    [Range(1, 3600)] int RepeatWindowSeconds,
    [Range(1, 720)] int LongStayHours,
    [Range(1, 3650)] int PhotoRetentionDays,
    string TimeFormat);

public record ActivityDto(long Id, DateTime Time, string User, string Type, string Action, string Item, string Ip);

// ============================ ingest (Python service) ============================
public record IngestResponse(long EventId, string Outcome, bool Recognized, string? Plate, long? SessionId, string Message);
public record HeartbeatRequest([Required] string CameraId);
