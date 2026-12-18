using Microsoft.EntityFrameworkCore;
using NoPlate.Api.Models;

namespace NoPlate.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Gate> Gates => Set<Gate>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<VehicleImage> VehicleImages => Set<VehicleImage>();
    public DbSet<ScanEvent> ScanEvents => Set<ScanEvent>();
    public DbSet<VehicleSession> VehicleSessions => Set<VehicleSession>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();

    protected override void ConfigureConventions(ModelConfigurationBuilder cfg)
    {
        // readable text values in the database instead of numbers
        cfg.Properties<UserRole>().HaveConversion<string>().HaveMaxLength(20);
        cfg.Properties<MovementDirection>().HaveConversion<string>().HaveMaxLength(10);
        cfg.Properties<CameraStatus>().HaveConversion<string>().HaveMaxLength(10);
        cfg.Properties<CameraConnType>().HaveConversion<string>().HaveMaxLength(20);
        cfg.Properties<RecognitionState>().HaveConversion<string>().HaveMaxLength(20);
        cfg.Properties<ScanOutcome>().HaveConversion<string>().HaveMaxLength(30);
        cfg.Properties<ReviewStatus>().HaveConversion<string>().HaveMaxLength(20);
        cfg.Properties<SessionStatus>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(60);
            e.Property(x => x.DisplayName).HasMaxLength(100);
        });

        b.Entity<Gate>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Camera>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.IpAddress).HasMaxLength(100);
            e.HasOne(x => x.Gate).WithMany(g => g.Cameras).HasForeignKey(x => x.GateId).OnDelete(DeleteBehavior.Restrict);
            // one entry camera and one exit camera per gate
            e.HasIndex(x => new { x.GateId, x.Direction }).IsUnique();
            e.HasIndex(x => x.IpAddress);
        });

        b.Entity<VehicleImage>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ContentType).HasMaxLength(60);
            e.HasIndex(x => x.CreatedAt);
        });

        b.Entity<ScanEvent>(e =>
        {
            e.Property(x => x.PlateRaw).HasMaxLength(40);
            e.Property(x => x.PlateNormalized).HasMaxLength(20);
            e.Property(x => x.VehicleStyle).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.Confidence).HasPrecision(5, 2);
            e.HasOne(x => x.Camera).WithMany().HasForeignKey(x => x.CameraId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Image).WithMany().HasForeignKey(x => x.ImageId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.CapturedAt);
            e.HasIndex(x => new { x.GateId, x.CapturedAt });
            // the unclear-plates queue: small, partial index
            e.HasIndex(x => new { x.ReviewStatus, x.CapturedAt }).HasFilter("state = 'Unrecognized'");
            // repeat-read window lookup
            e.HasIndex(x => new { x.PlateNormalized, x.Direction, x.CapturedAt });
        });

        b.Entity<VehicleSession>(e =>
        {
            e.Property(x => x.PlateNumber).HasMaxLength(20);
            e.Property(x => x.PlateNormalized).HasMaxLength(20);
            e.Property(x => x.VehicleStyle).HasMaxLength(20);
            e.Property(x => x.AddedBy).HasMaxLength(100);
            e.HasIndex(x => x.EnteredAt);
            e.HasIndex(x => x.LeftAt);
            e.HasIndex(x => x.PlateNormalized);
            e.HasIndex(x => x.EntryGateId);
            // a plate can be "inside" only once - enforced by the database itself, even under concurrency
            e.HasIndex(x => x.PlateNormalized).IsUnique().HasFilter("status = 'StillInside'").HasDatabaseName("ux_sessions_plate_inside");
            e.HasOne<VehicleImage>().WithMany().HasForeignKey(x => x.EntryImageId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<VehicleImage>().WithMany().HasForeignKey(x => x.ExitImageId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ActivityLog>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.Type).HasMaxLength(40);
            e.Property(x => x.IpAddress).HasMaxLength(60);
            e.HasIndex(x => x.At);
        });

        b.Entity<SystemSettings>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TimeFormat).HasMaxLength(10);
        });
    }
}
