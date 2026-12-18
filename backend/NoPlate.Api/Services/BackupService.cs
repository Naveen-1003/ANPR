using System.Collections;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.Models;

namespace NoPlate.Api.Services;

public record BackupTableResult(string Table, int Imported, int Skipped);
public record BackupImportResult(IReadOnlyList<BackupTableResult> Tables, int TotalImported, int TotalSkipped);

/// <summary>One-time download tickets: the browser downloads the (possibly huge) backup directly, without an Authorization header.</summary>
public class BackupTicketStore
{
    private readonly ConcurrentDictionary<string, (string User, DateTime Expires)> _tickets = new();

    public string Issue(string username)
    {
        foreach (var kv in _tickets) if (kv.Value.Expires < DateTime.UtcNow) _tickets.TryRemove(kv.Key, out _);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _tickets[token] = (username, DateTime.UtcNow.AddMinutes(2));
        return token;
    }

    /// <summary>Returns the username that asked for the backup, and burns the ticket (single use).</summary>
    public string? Redeem(string? token) =>
        token is not null && _tickets.TryRemove(token, out var t) && t.Expires >= DateTime.UtcNow ? t.User : null;
}

public interface IBackupService
{
    Task ExportAsync(Stream output, CancellationToken ct);
    Task<BackupImportResult> ImportAsync(Stream input, CancellationToken ct);
}

/// <summary>
/// Whole-database backup as ONE csv file, streamed (photos included, so it can be large).
/// Layout: header "table,data", then one row per database record: the table name and the record as JSON
/// (photos are base64 inside the JSON). Rows come in dependency order, first row is "meta", last row is "end"
/// (with the record counts) so an incomplete file is detected on import.
/// </summary>
public class BackupService(AppDbContext db, IActivityLogger audit, ILogger<BackupService> log) : IBackupService
{
    private const string Format = "noplate-backup";
    private const int Version = 1;

    private static readonly JsonSerializerOptions Json = Build();

    private static JsonSerializerOptions Build()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DropNavigationProperties } },
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    // entity -> entity navigation properties (Camera.Gate, Gate.Cameras, ScanEvent.Image ...) are not data; the foreign-key columns are
    private static void DropNavigationProperties(JsonTypeInfo ti)
    {
        if (ti.Kind != JsonTypeInfoKind.Object) return;
        for (var i = ti.Properties.Count - 1; i >= 0; i--)
        {
            var t = ti.Properties[i].PropertyType;
            var isEntity = t.IsClass && t.Namespace == typeof(User).Namespace;
            var isList = t != typeof(string) && t != typeof(byte[]) && typeof(IEnumerable).IsAssignableFrom(t);
            if (isEntity || isList) ti.Properties.RemoveAt(i);
        }
    }

    // ================================================================ export
    public async Task ExportAsync(Stream output, CancellationToken ct)
    {
        await using var w = new StreamWriter(output, new UTF8Encoding(false), 64 * 1024, leaveOpen: true) { NewLine = "\r\n" };
        var counts = new Dictionary<string, int>();
        await w.WriteLineAsync("table,data");
        await WriteRow(w, "meta", JsonSerializer.Serialize(new { format = Format, version = Version, created_at = DateTime.UtcNow, app = "No.plate" }, Json));

        await Dump(w, counts, "system_settings", db.SystemSettings.AsNoTracking().AsAsyncEnumerable(), ct);
        await Dump(w, counts, "users", db.Users.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "gates", db.Gates.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "cameras", db.Cameras.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "vehicle_images", db.VehicleImages.AsNoTracking().OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "scan_events", db.ScanEvents.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "vehicle_sessions", db.VehicleSessions.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);
        await Dump(w, counts, "activity_logs", db.ActivityLogs.AsNoTracking().OrderBy(x => x.Id).AsAsyncEnumerable(), ct);

        await WriteRow(w, "end", JsonSerializer.Serialize(counts, Json));
        await w.FlushAsync(ct);
        log.LogInformation("Backup exported: {Counts}", string.Join(", ", counts.Select(c => $"{c.Key}={c.Value}")));
    }

    private static async Task Dump<T>(StreamWriter w, Dictionary<string, int> counts, string table, IAsyncEnumerable<T> rows, CancellationToken ct)
    {
        var n = 0;
        await foreach (var r in rows.WithCancellation(ct))
        {
            await WriteRow(w, table, JsonSerializer.Serialize(r, Json));
            n++;
        }
        counts[table] = n;
    }

    private static Task WriteRow(StreamWriter w, string table, string json) =>
        w.WriteLineAsync($"{table},\"{json.Replace("\"", "\"\"")}\"");

    // ================================================================ import
    public async Task<BackupImportResult> ImportAsync(Stream input, CancellationToken ct)
    {
        using var text = new StreamReader(input, new UTF8Encoding(false), true, 64 * 1024);
        var reader = new CharSource(text);
        var header = await ReadRow(reader);
        if (header is null || header.Value.Table != "table") throw ApiException.BadRequest("This is not a No.plate backup file (missing header).");

        var results = new Dictionary<string, (int Imported, int Skipped)>();
        var batches = new Dictionary<string, List<object>>();
        Dictionary<string, int>? declared = null;
        var sawMeta = false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            while (await ReadRow(reader) is { } row)
            {
                ct.ThrowIfCancellationRequested();
                switch (row.Table)
                {
                    case "meta":
                        var meta = JsonDocument.Parse(row.Data).RootElement;
                        if (!meta.TryGetProperty("format", out var f) || f.GetString() != Format) throw ApiException.BadRequest("This is not a No.plate backup file.");
                        if (!meta.TryGetProperty("version", out var v) || v.GetInt32() > Version) throw ApiException.BadRequest("This backup was made by a newer version of the application.");
                        sawMeta = true;
                        break;
                    case "end":
                        declared = JsonSerializer.Deserialize<Dictionary<string, int>>(row.Data, Json);
                        break;
                    default:
                        if (!sawMeta) throw ApiException.BadRequest("Invalid backup file (missing information row).");
                        await Add(row.Table, row.Data, batches, results, ct);
                        break;
                }
            }
            if (declared is null) throw ApiException.BadRequest("The backup file is incomplete (the end marker is missing). Take the backup again.");
            foreach (var table in batches.Keys.ToList()) await Flush(table, batches, results, ct);

            foreach (var (table, count) in declared)
            {
                results.TryGetValue(table, out var r);
                if (r.Imported + r.Skipped != count) throw ApiException.BadRequest($"The backup file is incomplete: expected {count} rows for '{table}' but found {r.Imported + r.Skipped}.");
            }

            // identity columns: continue after the highest restored id
            foreach (var t in new[] { "scan_events", "vehicle_sessions", "activity_logs", "users" })
                await db.Database.ExecuteSqlRawAsync(
                    $"SELECT setval(pg_get_serial_sequence('{t}','id'), COALESCE((SELECT MAX(id) FROM {t}), 1), (SELECT COUNT(*) FROM {t}) > 0)", ct);

            var order = new[] { "system_settings", "users", "gates", "cameras", "vehicle_images", "scan_events", "vehicle_sessions", "activity_logs" };
            var list = results.OrderBy(r => Array.IndexOf(order, r.Key)).Select(r => new BackupTableResult(r.Key, r.Value.Imported, r.Value.Skipped)).ToList();
            var imported = list.Sum(x => x.Imported); var skipped = list.Sum(x => x.Skipped);
            audit.Add("Restore", $"Imported backup: {imported} records added, {skipped} already present", "Database");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            log.LogInformation("Backup imported: {Imported} added, {Skipped} skipped", imported, skipped);
            return new BackupImportResult(list, imported, skipped);
        }
        catch (JsonException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw ApiException.BadRequest("The backup file is damaged or incomplete (a record could not be read). Nothing was imported. Take the backup again.");
        }
        catch (DbUpdateException ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            log.LogWarning(ex, "Backup import rolled back");
            throw ApiException.Conflict("The backup conflicts with data that is already in the database (for example the same gate name or camera slot with a different ID). Nothing was imported. Restore into an empty database, or remove the conflicting records first.");
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task Add(string table, string data, Dictionary<string, List<object>> batches, Dictionary<string, (int, int)> results, CancellationToken ct)
    {
        object entity = table switch
        {
            "system_settings" => Read<SystemSettings>(data),
            "users" => Read<User>(data),
            "gates" => Read<Gate>(data),
            "cameras" => Read<Camera>(data),
            "vehicle_images" => Read<VehicleImage>(data),
            "scan_events" => Read<ScanEvent>(data),
            "vehicle_sessions" => Read<VehicleSession>(data),
            "activity_logs" => Read<ActivityLog>(data),
            _ => throw ApiException.BadRequest($"Unknown table '{table}' in the backup file."),
        };
        if (!batches.TryGetValue(table, out var list)) batches[table] = list = [];
        list.Add(entity);
        if (list.Count >= (table == "vehicle_images" ? 10 : 500)) await Flush(table, batches, results, ct);
    }

    private static T Read<T>(string data) =>
        JsonSerializer.Deserialize<T>(data, Json) ?? throw ApiException.BadRequest("The backup file contains an unreadable record.");

    private async Task Flush(string table, Dictionary<string, List<object>> batches, Dictionary<string, (int, int)> results, CancellationToken ct)
    {
        if (!batches.TryGetValue(table, out var list) || list.Count == 0) return;
        var added = table switch
        {
            "system_settings" => await Upsert(list.Cast<SystemSettings>(), ct),
            "users" => await AddNew(db.Users, list.Cast<User>(), x => x.Username, null, e => e.Id = 0, ct),
            "gates" => await AddNew(db.Gates, list.Cast<Gate>(), x => x.Id, g => g.Cameras = [], null, ct),
            "cameras" => await AddNew(db.Cameras, list.Cast<Camera>(), x => x.Id, null, null, ct),
            "vehicle_images" => await AddNew(db.VehicleImages, list.Cast<VehicleImage>(), x => x.Id, null, null, ct),
            "scan_events" => await AddNew(db.ScanEvents, list.Cast<ScanEvent>(), x => x.Id, null, null, ct),
            "vehicle_sessions" => await AddNew(db.VehicleSessions, list.Cast<VehicleSession>(), x => x.Id, null, null, ct),
            _ => await AddNew(db.ActivityLogs, list.Cast<ActivityLog>(), x => x.Id, null, null, ct),
        };
        results.TryGetValue(table, out var r);
        results[table] = (r.Item1 + added, r.Item2 + list.Count - added);
        list.Clear();
        db.ChangeTracker.Clear();
    }

    /// <summary>Insert the records whose key is not in the database yet; returns how many were added.</summary>
    private async Task<int> AddNew<T, TKey>(DbSet<T> set, IEnumerable<T> items, System.Linq.Expressions.Expression<Func<T, TKey>> key,
        Action<T>? prepare, Action<T>? beforeAdd, CancellationToken ct) where T : class
    {
        var rows = items.ToList();
        var getKey = key.Compile();
        var keys = rows.Select(getKey).ToList();
        var param = key.Parameters[0];
        var contains = System.Linq.Expressions.Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(TKey)],
            System.Linq.Expressions.Expression.Constant(keys), key.Body);
        var existing = (await set.AsNoTracking().Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(contains, param)).Select(key).ToListAsync(ct)).ToHashSet();
        var fresh = new List<T>();
        foreach (var r in rows)
        {
            if (existing.Contains(getKey(r))) continue;
            prepare?.Invoke(r); beforeAdd?.Invoke(r);
            fresh.Add(r);
        }
        if (fresh.Count > 0) { set.AddRange(fresh); await db.SaveChangesAsync(ct); }
        return fresh.Count;
    }

    private async Task<int> Upsert(IEnumerable<SystemSettings> items, CancellationToken ct)
    {
        var src = items.First();
        var cur = await db.SystemSettings.FirstOrDefaultAsync(ct);
        if (cur is null) { src.Id = 1; db.SystemSettings.Add(src); }
        else { cur.OcrConfidenceThreshold = src.OcrConfidenceThreshold; cur.RepeatWindowSeconds = src.RepeatWindowSeconds; cur.PhotoRetentionDays = src.PhotoRetentionDays; cur.TimeFormat = src.TimeFormat; }
        await db.SaveChangesAsync(ct);
        return 1;
    }

    // ---------------------------------------------------------------- csv row reader ("table","data", RFC 4180 quoting)
    /// <summary>Async-only character reader (Kestrel's request body does not allow synchronous reads).</summary>
    private sealed class CharSource(TextReader r)
    {
        private readonly char[] _buf = new char[64 * 1024];
        private int _pos, _len;

        private async ValueTask<bool> Fill()
        {
            if (_pos < _len) return true;
            _len = await r.ReadAsync(_buf.AsMemory());
            _pos = 0;
            return _len > 0;
        }

        public async ValueTask<int> Peek() => await Fill() ? _buf[_pos] : -1;
        public async ValueTask<int> Read() => await Fill() ? _buf[_pos++] : -1;
    }

    private static async Task<(string Table, string Data)?> ReadRow(CharSource r)
    {
        while (true)
        {
            if (await r.Peek() < 0) return null;
            var table = new StringBuilder();
            int c;
            while ((c = await r.Read()) >= 0 && c != ',' && c != '\n' && c != '\r') table.Append((char)c);
            if (c == '\n' || c == '\r')
            {
                if (c == '\r' && await r.Peek() == '\n') await r.Read();
                if (table.ToString().Trim().Length == 0) continue;      // blank line
                return (table.ToString().Trim().TrimStart('\uFEFF'), "");
            }
            var data = new StringBuilder();
            if (await r.Peek() == '"')
            {
                await r.Read();
                while ((c = await r.Read()) >= 0)
                {
                    if (c == '"') { if (await r.Peek() == '"') { await r.Read(); data.Append('"'); } else break; }
                    else data.Append((char)c);
                }
                while ((c = await r.Peek()) == '\r' || c == '\n') await r.Read();   // end of the row
            }
            else
            {
                while ((c = await r.Read()) >= 0 && c != '\n' && c != '\r') data.Append((char)c);
                if (c == '\r' && await r.Peek() == '\n') await r.Read();
            }
            return (table.ToString().Trim().TrimStart('\uFEFF'), data.ToString());
        }
    }
}
