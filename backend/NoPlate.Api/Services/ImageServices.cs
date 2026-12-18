using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Data;
using NoPlate.Api.Models;
using SkiaSharp;

namespace NoPlate.Api.Services;

/// <summary>
/// Where vehicle photos live. Today: inside PostgreSQL (table vehicle_images). When the team decides to
/// move them to disk / MinIO / cloud, only a new implementation of this interface is needed.
/// </summary>
public interface IImageStorage
{
    /// <summary>Adds the image to the current unit of work (saved together with the caller's SaveChanges).</summary>
    Guid Stage(byte[] data, string contentType, int? width, int? height);
    Task<(byte[] Data, string ContentType)?> GetAsync(Guid id, CancellationToken ct);
    Task<int> PurgeOlderThanAsync(DateTime cutoffUtc, CancellationToken ct);
}

public class DbImageStorage(AppDbContext db) : IImageStorage
{
    public Guid Stage(byte[] data, string contentType, int? width, int? height)
    {
        var img = new VehicleImage { Data = data, ContentType = contentType, SizeBytes = data.Length, Width = width, Height = height };
        db.VehicleImages.Add(img);
        return img.Id;
    }

    public async Task<(byte[] Data, string ContentType)?> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await db.VehicleImages.AsNoTracking().Where(i => i.Id == id)
            .Select(i => new { i.Data, i.ContentType }).FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Data, row.ContentType);
    }

    public Task<int> PurgeOlderThanAsync(DateTime cutoffUtc, CancellationToken ct) =>
        db.VehicleImages.Where(i => i.CreatedAt < cutoffUtc).ExecuteDeleteAsync(ct);   // FKs are SET NULL
}

public class InvalidImageException(string message) : Exception(message);

/// <summary>Shrinks every photo to max 1280 px and WebP (quality 75): roughly 40-120 KB per vehicle.</summary>
public static class ImageProcessor
{
    public const int MaxSide = 1280;
    public const int Quality = 75;

    public static (byte[] Data, string ContentType, int Width, int Height) Compress(byte[] input)
    {
        SKBitmap? decoded;
        try { decoded = SKBitmap.Decode(input); }
        catch (Exception) { decoded = null; }       // SkiaSharp throws (not returns null) for unknown formats
        using var original = decoded ?? throw new InvalidImageException("The uploaded file is not a readable image (JPEG, PNG or WebP expected).");
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(original.Width, original.Height));
        var w = Math.Max(1, (int)Math.Round(original.Width * scale));
        var h = Math.Max(1, (int)Math.Round(original.Height * scale));
        using var resized = scale < 1.0 ? original.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) : original.Copy();
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Webp, Quality);
        return (data.ToArray(), "image/webp", w, h);
    }
}

/// <summary>Deletes photos older than the "photo retention days" setting, once a day. History rows stay; only the picture goes.</summary>
public class ImageRetentionService(IServiceScopeFactory scopes, ILogger<ImageRetentionService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stop).ContinueWith(_ => { });
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var settings = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetAsync(stop);
                var storage = scope.ServiceProvider.GetRequiredService<IImageStorage>();
                var removed = await storage.PurgeOlderThanAsync(DateTime.UtcNow.AddDays(-settings.PhotoRetentionDays), stop);
                if (removed > 0) log.LogInformation("Photo retention removed {Count} photos older than {Days} days", removed, settings.PhotoRetentionDays);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogError(ex, "Photo retention job failed"); }
            await Task.Delay(TimeSpan.FromHours(24), stop).ContinueWith(_ => { });
        }
    }
}
