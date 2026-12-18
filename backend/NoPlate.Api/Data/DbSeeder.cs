using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Helpers;
using NoPlate.Api.Models;
using SkiaSharp;

namespace NoPlate.Api.Data;

/// <summary>Creates the first users / settings, and (Development only, Seed:DemoData=true) demo gates, cameras and history.</summary>
public static class DbSeeder
{
    public static async Task RunAsync(IServiceProvider sp, IConfiguration cfg, ILogger log)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        if (!await db.SystemSettings.AnyAsync()) db.SystemSettings.Add(new SystemSettings());

        // One-off repair: older builds logged the display name ("Administrator") for some actions instead of the login name ("admin").
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE activity_logs a SET username = u.username FROM users u WHERE a.username = u.display_name AND a.username <> u.username");

        if (!await db.Users.AnyAsync())
        {
            var adminPw = cfg["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(adminPw) || adminPw.StartsWith("CHANGE_ME"))
                log.LogWarning("No users exist and Seed:AdminPassword is not set; nobody can sign in. Set Seed:AdminPassword and restart.");
            else
            {
                db.Users.Add(new User { Username = (cfg["Seed:AdminUsername"] ?? "admin").ToLowerInvariant(), DisplayName = "Administrator", Role = UserRole.Admin, PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPw) });
                var secPw = cfg["Seed:SecurityPassword"];
                if (!string.IsNullOrWhiteSpace(secPw) && !secPw.StartsWith("CHANGE_ME"))
                    db.Users.Add(new User { Username = (cfg["Seed:SecurityUsername"] ?? "security").ToLowerInvariant(), DisplayName = "Guard", Role = UserRole.Security, PasswordHash = BCrypt.Net.BCrypt.HashPassword(secPw) });
                log.LogInformation("Created the initial user accounts.");
            }
        }
        await db.SaveChangesAsync();

        if (cfg.GetValue<bool>("Seed:DemoData") && !await db.Gates.AnyAsync()) await SeedDemoAsync(db, log);
    }

    private static readonly (string Plate, string Style)[] Pool =
    [
        ("TN 09 KL 4012","pickup"),("TN 07 MN 8834","van"),("TN 01 CR 1920","sedan"),("TN 22 BX 6501","lorry"),("TN 10 GH 3319","suv"),
        ("TN 48 BK 7731","bike"),("TN 45 AX 2210","car"),("TN 09 PQ 8821","car"),("TN 14 RT 9011","auto"),("TN 37 CS 4812","car"),
        ("TN 18 VV 4312","bike"),("TN 04 LP 7610","car"),("TN 09 DE 5520","suv"),("TN 02 JJ 8190","bike"),("TN 11 BC 3019","van"),
        ("TN 07 ZZ 6712","bus"),("TN 10 XY 3341","car"),("TN 22 DK 1190","bike"),("KA 05 MJ 7782","car"),("KL 07 CQ 6204","van"),
        ("TN 09 AB 5678","car"),("TN 07 CD 9102","car"),("TN 45 BR 9021","suv"),("TN 09 AT 1147","bike"),("TN 33 EF 4501","car"),
        ("TN 66 GH 2020","auto"),("TN 55 JK 7788","bike"),("TN 39 LM 6543","car"),("TN 12 NP 1234","bike"),("TN 21 QR 9876","van")
    ];

    private static async Task SeedDemoAsync(AppDbContext db, ILogger log)
    {
        var rnd = new Random(42);
        var now = DateTime.UtcNow;
        var gates = new[]
        {
            new Gate { Id = "GATE-01", Name = "Main Gate", Location = "Campus front entrance", Notes = "Primary entry and exit for cars and two-wheelers" },
            new Gate { Id = "GATE-02", Name = "Back Gate", Location = "Rear campus entrance", Notes = "Staff and service vehicles" }
        };
        db.Gates.AddRange(gates);
        var cams = new[]
        {
            new Camera { Id = "CAM-G1-ENT-01", Name = "Main Gate Entry Camera", GateId = "GATE-01", Direction = MovementDirection.Entry, IpAddress = "192.168.10.21", Notes = "Incoming vehicle camera at Main Gate", LastSeenAt = now },
            new Camera { Id = "CAM-G1-EXT-01", Name = "Main Gate Exit Camera", GateId = "GATE-01", Direction = MovementDirection.Exit, IpAddress = "192.168.10.22", Notes = "Outgoing vehicle camera at Main Gate", LastSeenAt = now },
            new Camera { Id = "CAM-G2-ENT-01", Name = "Back Gate Entry Camera", GateId = "GATE-02", Direction = MovementDirection.Entry, IpAddress = "192.168.10.31", ConnType = CameraConnType.Onvif, Notes = "Staff & delivery entry lane", LastSeenAt = now.AddMinutes(-2) }
        };
        db.Cameras.AddRange(cams);

        // a few placeholder pictures (drawn, not real photos) shared by many rows
        var photos = new Dictionary<string, Guid>();
        foreach (var style in new[] { "car", "bike", "van", "lorry" })
            foreach (var blurred in new[] { false, true })
            {
                var bytes = Placeholder(style, blurred);
                var img = new VehicleImage { Data = bytes, ContentType = "image/webp", SizeBytes = bytes.Length, Width = 640, Height = 360 };
                db.VehicleImages.Add(img);
                photos[$"{style}-{blurred}"] = img.Id;
            }
        string PhotoStyle(string s) => s is "bike" or "van" or "lorry" ? s : "car";
        Guid Photo(string s, bool blur = false) => photos[$"{PhotoStyle(s)}-{blur}"];
        await db.SaveChangesAsync();

        var gateIds = new[] { gates[0], gates[0], gates[0], gates[1] };
        VehicleSession Visit(int poolIdx, DateTime entered, DateTime? left)
        {
            var (plate, style) = Pool[poolIdx];
            var g = gateIds[rnd.Next(gateIds.Length)];
            var norm = PlateHelper.Normalize(plate);
            var s = new VehicleSession
            {
                PlateNumber = plate, PlateNormalized = norm, VehicleStyle = style, EnteredAt = entered, LeftAt = left,
                EntryGateId = g.Id, EntryGateName = g.Name, EntryCameraId = g.Id == "GATE-01" ? "CAM-G1-ENT-01" : "CAM-G2-ENT-01",
                EntryCameraName = g.Id == "GATE-01" ? "Main Gate Entry Camera" : "Back Gate Entry Camera", EntryImageId = Photo(style), AddedBy = "ANPR camera"
            };
            if (left is null) s.Status = SessionStatus.StillInside;
            else
            {
                s.Status = SessionStatus.Completed; s.DurationMinutes = Mapping.Minutes(entered, left.Value);
                s.ExitGateId = "GATE-01"; s.ExitGateName = "Main Gate"; s.ExitCameraId = "CAM-G1-EXT-01"; s.ExitCameraName = "Main Gate Exit Camera"; s.ExitImageId = Photo(style);
            }
            return s;
        }

        // history: the last 20 days (completed visits)
        var todayStart = TimeHelper.IstDayStartUtc(now);
        for (var d = 20; d >= 1; d--)
        {
            var day = todayStart.AddDays(-d);
            var count = rnd.Next(14, 26);
            var used = new HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                int p; do { p = rnd.Next(Pool.Length); } while (!used.Add(p) && used.Count < Pool.Length);
                var entered = day.AddHours(1.5 + rnd.NextDouble() * 9).AddMinutes(rnd.Next(60));
                var stay = rnd.NextDouble() < 0.08 ? rnd.Next(11 * 60, 15 * 60) : rnd.Next(25, 9 * 60);
                db.VehicleSessions.Add(Visit(p, entered, entered.AddMinutes(stay)));
            }
        }
        // today: some left already, ten are still inside
        var insidePlates = new HashSet<int>();
        for (var i = 0; i < 10; i++)
        {
            var p = i; insidePlates.Add(p);
            var entered = now.AddMinutes(-(i == 0 ? 11 * 60 : rnd.Next(20, 8 * 60)));
            var s = Visit(p, entered, null);
            if (p == 5 || p == 14) { s.VehicleStyle = Pool[p].Style; }
            db.VehicleSessions.Add(s);
        }
        for (var i = 10; i < 22; i++)
        {
            var entered = now.AddMinutes(-rnd.Next(90, 9 * 60));
            db.VehicleSessions.Add(Visit(i, entered, entered.AddMinutes(rnd.Next(20, 80))));
        }
        await db.SaveChangesAsync();

        // live feed: recent recognised captures
        var recent = await db.VehicleSessions.AsNoTracking().Where(s => s.EnteredAt != null).OrderByDescending(s => s.EnteredAt).Take(8).ToListAsync();
        foreach (var s in recent)
            db.ScanEvents.Add(new ScanEvent
            {
                CapturedAt = s.EnteredAt!.Value, CameraId = s.EntryCameraId, GateId = s.EntryGateId, GateName = s.EntryGateName, CameraName = s.EntryCameraName,
                Direction = MovementDirection.Entry, PlateRaw = s.PlateNumber, PlateNormalized = s.PlateNormalized, Confidence = 90 + rnd.Next(10),
                VehicleStyle = s.VehicleStyle, ImageId = s.EntryImageId, State = RecognitionState.Recognized,
                Outcome = ScanOutcome.EntryRecorded, Reason = "Entry recorded.", SessionId = s.Id
            });
        var exits = await db.VehicleSessions.AsNoTracking().Where(s => s.LeftAt != null).OrderByDescending(s => s.LeftAt).Take(5).ToListAsync();
        foreach (var s in exits)
            db.ScanEvents.Add(new ScanEvent
            {
                CapturedAt = s.LeftAt!.Value, CameraId = s.ExitCameraId, GateId = s.ExitGateId, GateName = s.ExitGateName, CameraName = s.ExitCameraName,
                Direction = MovementDirection.Exit, PlateRaw = s.PlateNumber, PlateNormalized = s.PlateNormalized, Confidence = 88 + rnd.Next(12),
                VehicleStyle = s.VehicleStyle, ImageId = s.ExitImageId, State = RecognitionState.Recognized,
                Outcome = ScanOutcome.ExitRecorded, Reason = "Exit recorded.", SessionId = s.Id
            });

        // unclear captures waiting for a guard
        (string Reason, string Guess, string Style, MovementDirection Dir, decimal Conf, int Ago)[] unclear =
        [
            ("Blurred image", "TN 09 ?? 5678", "car", MovementDirection.Entry, 41, 22),
            ("Low confidence", "TN 07 MN 8834", "van", MovementDirection.Exit, 62, 41),
            ("Glare", "KA 77 ?? 331", "bike", MovementDirection.Entry, 33, 85),
            ("Plate partly hidden", "TN 45 ?? ???", "bike", MovementDirection.Entry, 27, 130),
            ("No plate found", "", "car", MovementDirection.Exit, 0, 176),
            ("Blurred image", "TN 38 ?? 2090", "car", MovementDirection.Entry, 38, 220)
        ];
        foreach (var u in unclear)
        {
            var g = u.Dir == MovementDirection.Entry ? gates[0] : gates[0];
            db.ScanEvents.Add(new ScanEvent
            {
                CapturedAt = now.AddMinutes(-u.Ago), CameraId = u.Dir == MovementDirection.Entry ? "CAM-G1-ENT-01" : "CAM-G1-EXT-01", GateId = g.Id, GateName = g.Name,
                CameraName = u.Dir == MovementDirection.Entry ? "Main Gate Entry Camera" : "Main Gate Exit Camera", Direction = u.Dir,
                PlateRaw = u.Guess.Length == 0 ? null : u.Guess, Confidence = u.Conf, VehicleStyle = u.Style, ImageId = Photo(u.Style, true),
                State = RecognitionState.Unrecognized, Outcome = ScanOutcome.NeedsIdentification, Reason = u.Reason, ReviewStatus = ReviewStatus.Pending
            });
        }
        await db.SaveChangesAsync();
        log.LogInformation("Demo data created (2 gates, 3 cameras, {Sessions} visits).", await db.VehicleSessions.CountAsync());
    }

    /// <summary>A simple drawn picture so the UI has something to show without real camera photos.</summary>
    private static byte[] Placeholder(string style, bool blurred)
    {
        using var bmp = new SKBitmap(640, 360);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(new SKColor(0xEE, 0xF2, 0xF7));
            using var road = new SKPaint { Color = new SKColor(0xC9, 0xD3, 0xDF) };
            c.DrawRect(0, 250, 640, 110, road);
            using var body = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var line = new SKPaint { Color = new SKColor(0x33, 0x41, 0x55), IsStroke = true, StrokeWidth = 5, IsAntialias = true };
            using var dark = new SKPaint { Color = new SKColor(0x0F, 0x17, 0x2A), IsAntialias = true };
            using var plate = new SKPaint { Color = new SKColor(0xF8, 0xFA, 0xFC), IsAntialias = true };
            using var text = new SKPaint { Color = new SKColor(0x0F, 0x17, 0x2A), IsAntialias = true };
            using var font = new SKFont(SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold), 22);
            if (style == "bike")
            {
                c.DrawCircle(210, 250, 55, line); c.DrawCircle(430, 250, 55, line);
                c.DrawLine(210, 250, 300, 160, line); c.DrawLine(300, 160, 430, 250, line); c.DrawLine(300, 160, 380, 150, line);
                c.DrawRect(300, 205, 90, 36, plate); c.DrawText("TN 09 ##", 306, 232, SKTextAlign.Left, font, text);
            }
            else
            {
                var w = style == "lorry" ? 520f : 440f;
                var left = (640 - w) / 2;
                c.DrawRoundRect(left, 130, w, 120, 18, 18, body); c.DrawRoundRect(left, 130, w, 120, 18, 18, line);
                c.DrawRect(left + 40, 100, w - 140, 40, body); c.DrawRect(left + 40, 100, w - 140, 40, line);
                c.DrawCircle(left + 80, 255, 38, dark); c.DrawCircle(left + w - 80, 255, 38, dark);
                c.DrawRect(320 - 70, 200, 140, 38, plate); c.DrawRect(320 - 70, 200, 140, 38, line);
                c.DrawText("TN 09 AB 5678", 320 - 62, 228, SKTextAlign.Left, font, text);
            }
        }
        using var img = SKImage.FromBitmap(bmp);
        if (blurred)
        {
            using var surface = SKSurface.Create(new SKImageInfo(640, 360));
            using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(5, 5) };
            surface.Canvas.DrawImage(img, 0, 0, new SKSamplingOptions(), paint);
            using var snap = surface.Snapshot();
            return snap.Encode(SKEncodedImageFormat.Webp, 70).ToArray();
        }
        return img.Encode(SKEncodedImageFormat.Webp, 80).ToArray();
    }
}
