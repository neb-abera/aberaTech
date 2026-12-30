using Microsoft.EntityFrameworkCore;

namespace aberaTech.Fitness.Data;

public class FitnessDbContext(DbContextOptions<FitnessDbContext> options) : DbContext(options)
{
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<StrengthSet> StrengthSets => Set<StrengthSet>();
    public DbSet<BodyMetric> BodyMetrics => Set<BodyMetric>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<AthleteSettings> Settings => Set<AthleteSettings>();
    public DbSet<LockedPrediction> Predictions => Set<LockedPrediction>();
    public DbSet<AftResult> AftResults => Set<AftResult>();
    public DbSet<FbiResult> FbiResults => Set<FbiResult>();
    public DbSet<ThresholdEntry> Thresholds => Set<ThresholdEntry>();
    public DbSet<RaceResult> RaceResults => Set<RaceResult>();
    public DbSet<TrainingPlace> TrainingPlaces => Set<TrainingPlace>();
    public DbSet<Lap> Laps => Set<Lap>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<OwnerDocument> Documents => Set<OwnerDocument>();
    public DbSet<OneDriveConnection> OneDriveConnections => Set<OneDriveConnection>();

    public DbSet<DxaScan> DxaScans => Set<DxaScan>();
    public DbSet<LoseItDay> LoseItDays => Set<LoseItDay>();
    public DbSet<RestingRate> RestingRates => Set<RestingRate>();
    public DbSet<PredictionFiling> Filings => Set<PredictionFiling>();

    /// <summary>
    /// A filing is read only. Refused here: a delete, and any change but
    /// setting its Notion link for the first time.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RefuseFilingChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RefuseFilingChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void RefuseFilingChanges()
    {
        foreach (var entry in ChangeTracker.Entries<PredictionFiling>())
        {
            if (entry.State == EntityState.Deleted)
            {
                throw new FilingLockedException("A filed prediction is never deleted.");
            }

            if (entry.State != EntityState.Modified) continue;

            foreach (var property in entry.Properties.Where(p => p.IsModified))
            {
                var linkSetOnce = property.Metadata.Name == nameof(PredictionFiling.NotionUrl)
                                  && property.OriginalValue is null;
                if (!linkSetOnce)
                {
                    throw new FilingLockedException(
                        $"A filed prediction is read only. {property.Metadata.Name} cannot change.");
                }
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Idempotent imports: the same external record lands on the same row.
        modelBuilder.Entity<Activity>()
            .HasIndex(a => new { a.Source, a.ExternalId })
            .IsUnique()
            .HasFilter("\"ExternalId\" IS NOT NULL");

        modelBuilder.Entity<Activity>()
            .HasIndex(a => a.StartedAt);

        modelBuilder.Entity<Activity>()
            .HasMany(a => a.Sets)
            .WithOne()
            .HasForeignKey(s => s.ActivityId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Activity>()
            .HasMany(a => a.Laps)
            .WithOne()
            .HasForeignKey(l => l.ActivityId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Lap>().Property(l => l.Intensity).HasMaxLength(16);

        modelBuilder.Entity<OneDriveConnection>().Property(c => c.Id).ValueGeneratedNever();
        modelBuilder.Entity<OneDriveConnection>().Property(c => c.ProtectedRefreshToken).HasMaxLength(8192);
        modelBuilder.Entity<DxaScan>().HasIndex(s => s.Date).IsUnique();
        modelBuilder.Entity<LoseItDay>().HasKey(d => d.Date);
        modelBuilder.Entity<RestingRate>().HasIndex(r => r.Date).IsUnique();
        modelBuilder.Entity<BodyMetric>().Property(m => m.BodyFatSource).HasMaxLength(16);
        modelBuilder.Entity<SyncState>().HasKey(s => s.Source);
        modelBuilder.Entity<SyncState>().Property(s => s.Source).HasMaxLength(32);
        modelBuilder.Entity<SyncState>().Property(s => s.LastOutcome).HasMaxLength(256);

        // One weigh-in per day; a second entry that day is a correction.
        modelBuilder.Entity<BodyMetric>()
            .HasIndex(m => m.Date)
            .IsUnique();

        modelBuilder.Entity<Goal>()
            .HasIndex(g => g.Metric)
            .IsUnique();

        modelBuilder.Entity<Activity>().Property(a => a.Source).HasMaxLength(32);
        modelBuilder.Entity<Activity>().Property(a => a.ExternalId).HasMaxLength(128);
        modelBuilder.Entity<Activity>().Property(a => a.Sport).HasMaxLength(16);
        modelBuilder.Entity<Activity>().Property(a => a.Name).HasMaxLength(256);
        modelBuilder.Entity<StrengthSet>().Property(s => s.Exercise).HasMaxLength(128);
        modelBuilder.Entity<Goal>().Property(g => g.Metric).HasMaxLength(64);
        modelBuilder.Entity<Goal>().Property(g => g.Label).HasMaxLength(128);
        modelBuilder.Entity<LockedPrediction>().Property(p => p.Note).HasMaxLength(512);
        modelBuilder.Entity<LockedPrediction>().HasIndex(p => p.TargetDate);

        // One test per day; a second entry that day is a correction.
        modelBuilder.Entity<AftResult>()
            .HasIndex(r => r.Date)
            .IsUnique();

        modelBuilder.Entity<FbiResult>()
            .HasIndex(r => r.Date)
            .IsUnique();

        modelBuilder.Entity<ThresholdEntry>().Property(t => t.Kind).HasMaxLength(16);
        modelBuilder.Entity<ThresholdEntry>().Property(t => t.Source).HasMaxLength(200);
        modelBuilder.Entity<ThresholdEntry>().HasIndex(t => new { t.Kind, t.MeasuredOn });

        modelBuilder.Entity<RaceResult>().Property(r => r.Name).HasMaxLength(128);
        modelBuilder.Entity<RaceResult>().HasIndex(r => r.Date);
        modelBuilder.Entity<TrainingPlace>().Property(p => p.Place).HasMaxLength(128);

        modelBuilder.Entity<PredictionFiling>().HasIndex(f => f.FiledAt);
        modelBuilder.Entity<PredictionFiling>().Property(f => f.NotionUrl).HasMaxLength(512);

        modelBuilder.Entity<OwnerDocument>().HasKey(d => d.Key);
        modelBuilder.Entity<OwnerDocument>().Property(d => d.Key).HasMaxLength(64);
        modelBuilder.Entity<OwnerDocument>().Property(d => d.Json).HasColumnType("jsonb");
    }
}

/// <summary>A change to a filed prediction, which is read only.</summary>
public sealed class FilingLockedException(string message) : InvalidOperationException(message);
