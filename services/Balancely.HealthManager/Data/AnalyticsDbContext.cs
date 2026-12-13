using Balancely.HealthManager.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balancely.HealthManager.Data;

public sealed class AnalyticsDbContext(
    DbContextOptions<AnalyticsDbContext> options)
    : DbContext(options)
{
    public DbSet<BackendMetricSnapshot> BackendMetricSnapshots =>
        Set<BackendMetricSnapshot>();

    public DbSet<TrafficSnapshot> TrafficSnapshots =>
        Set<TrafficSnapshot>();

    public DbSet<BackendHealthEvent> BackendHealthEvents =>
        Set<BackendHealthEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<BackendMetricSnapshot>(entity =>
        {
            entity.ToTable("backend_metric_snapshots");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Id)
                .ValueGeneratedOnAdd();

            entity.Property(x => x.BackendId)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.CapturedAtUtc)
                .IsRequired();

            entity.Property(x => x.AverageResponseTimeMs)
                .HasColumnType("double precision");

            entity.HasIndex(x => new
            {
                x.BackendId,
                x.CapturedAtUtc
            });

            entity.HasIndex(x => x.CapturedAtUtc);
        });


        modelBuilder.Entity<TrafficSnapshot>(entity =>
        {
            entity.ToTable("traffic_snapshots");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Id)
                .ValueGeneratedOnAdd();

            entity.Property(x => x.BackendId)
                .HasMaxLength(100)
                .IsRequired(false);

            entity.Property(x => x.CapturedAtUtc)
                .IsRequired();

            entity.Property(x => x.RequestsPerSecond)
                .HasColumnType("double precision");

            entity.HasIndex(x => x.CapturedAtUtc);

            entity.HasIndex(x => new
            {
                x.BackendId,
                x.CapturedAtUtc
            });
        });

        modelBuilder.Entity<BackendHealthEvent>(entity =>
        {
            entity.ToTable("backend_health_events");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Id)
                .ValueGeneratedOnAdd();

            entity.Property(x => x.BackendId)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.Status)
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.Message)
                .HasMaxLength(500)
                .IsRequired();

            entity.Property(x => x.OccurredAtUtc)
                .IsRequired();

            entity.HasIndex(x => new
            {
                x.BackendId,
                x.OccurredAtUtc
            });

            entity.HasIndex(x => x.OccurredAtUtc);
        });
    }
}
