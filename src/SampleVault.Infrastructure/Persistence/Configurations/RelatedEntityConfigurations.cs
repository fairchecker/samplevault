using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Persistence.Configurations;

public sealed class SampleBlobConfiguration : IEntityTypeConfiguration<SampleBlob>
{
    public void Configure(EntityTypeBuilder<SampleBlob> builder)
    {
        builder.ToTable("sample_blobs");

        builder.HasKey(x => x.SampleId);
        builder.Property(x => x.SampleId).HasColumnName("sample_id");
        builder.Property(x => x.Algorithm).HasColumnName("algorithm").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.OriginalSizeBytes).HasColumnName("original_size_bytes");
        builder.Property(x => x.CompressedSizeBytes).HasColumnName("compressed_size_bytes");
        builder.Property(x => x.CompressedData).HasColumnName("compressed_data").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.StoredAtUtc).HasColumnName("stored_at_utc");

        builder.HasOne(x => x.Sample)
            .WithOne(s => s.Blob)
            .HasForeignKey<SampleBlob>(x => x.SampleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SampleWaveformConfiguration : IEntityTypeConfiguration<SampleWaveform>
{
    public void Configure(EntityTypeBuilder<SampleWaveform> builder)
    {
        builder.ToTable("sample_waveforms");

        builder.HasKey(x => x.SampleId);
        builder.Property(x => x.SampleId).HasColumnName("sample_id");
        builder.Property(x => x.BucketCount).HasColumnName("bucket_count");
        builder.Property(x => x.Peaks).HasColumnName("peaks").HasColumnType("real[]").IsRequired();
        builder.Property(x => x.Rms).HasColumnName("rms").HasColumnType("real[]").IsRequired();
        builder.Property(x => x.DurationSeconds).HasColumnName("duration_seconds");
        builder.Property(x => x.GeneratedAtUtc).HasColumnName("generated_at_utc");

        builder.HasOne(x => x.Sample)
            .WithOne(s => s.Waveform)
            .HasForeignKey<SampleWaveform>(x => x.SampleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SampleProcessingJobConfiguration : IEntityTypeConfiguration<SampleProcessingJob>
{
    public void Configure(EntityTypeBuilder<SampleProcessingJob> builder)
    {
        builder.ToTable("sample_processing_jobs");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.SampleId).HasColumnName("sample_id");
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        builder.Property(x => x.MaxAttempts).HasColumnName("max_attempts");
        builder.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(2000);
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.NextAttemptAtUtc).HasColumnName("next_attempt_at_utc");
        builder.Property(x => x.LockedUntilUtc).HasColumnName("locked_until_utc");
        builder.Property(x => x.WorkerId).HasColumnName("worker_id").HasMaxLength(128);
        builder.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");

        builder.HasOne(x => x.Sample)
            .WithOne(s => s.ProcessingJob)
            .HasForeignKey<SampleProcessingJob>(x => x.SampleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.SampleId).IsUnique().HasDatabaseName("ix_processing_jobs_sample_id");
        builder.HasIndex(x => new { x.Status, x.NextAttemptAtUtc, x.LockedUntilUtc })
            .HasDatabaseName("ix_processing_jobs_claim");
    }
}

public sealed class WatchedFolderConfiguration : IEntityTypeConfiguration<WatchedFolder>
{
    public void Configure(EntityTypeBuilder<WatchedFolder> builder)
    {
        builder.ToTable("watched_folders");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Path).HasColumnName("path").HasMaxLength(1024).IsRequired();
        builder.Property(x => x.IncludeSubdirectories).HasColumnName("include_subdirectories");
        builder.Property(x => x.IsEnabled).HasColumnName("is_enabled");
        builder.Property(x => x.DefaultTags).HasColumnName("default_tags").HasColumnType("text[]").IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.LastScannedAtUtc).HasColumnName("last_scanned_at_utc");
        builder.Property(x => x.LastScanFilesFound).HasColumnName("last_scan_files_found");
        builder.Property(x => x.LastScanFilesImported).HasColumnName("last_scan_files_imported");
        builder.Property(x => x.LastScanError).HasColumnName("last_scan_error").HasMaxLength(2000);

        builder.HasIndex(x => x.Path).IsUnique().HasDatabaseName("ix_watched_folders_path");
    }
}
