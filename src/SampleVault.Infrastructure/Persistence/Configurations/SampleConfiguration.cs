using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Persistence.Configurations;

public sealed class SampleConfiguration : IEntityTypeConfiguration<Sample>
{
    public void Configure(EntityTypeBuilder<Sample> builder)
    {
        builder.ToTable("samples");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
        builder.Property(x => x.OriginalFileName).HasColumnName("original_file_name").HasMaxLength(512).IsRequired();
        builder.Property(x => x.Extension).HasColumnName("extension").HasMaxLength(32).IsRequired();
        builder.Property(x => x.ContentType).HasColumnName("content_type").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Sha256Hash).HasColumnName("sha256_hash").HasMaxLength(64).IsRequired();

        builder.Property(x => x.OriginalSizeBytes).HasColumnName("original_size_bytes");
        builder.Property(x => x.CompressedSizeBytes).HasColumnName("compressed_size_bytes");
        builder.Property(x => x.CompressionAlgorithm).HasColumnName("compression_algorithm").HasConversion<string>().HasMaxLength(16);

        builder.Property(x => x.SourceType).HasColumnName("source_type").HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.SourceFilePath).HasColumnName("source_file_path").HasMaxLength(1024);
        builder.Property(x => x.WatchedFolderId).HasColumnName("watched_folder_id");

        builder.Property(x => x.DurationSeconds).HasColumnName("duration_seconds");
        builder.Property(x => x.SampleRate).HasColumnName("sample_rate");
        builder.Property(x => x.Channels).HasColumnName("channels");
        builder.Property(x => x.BitDepth).HasColumnName("bit_depth");
        builder.Property(x => x.AudioCodec).HasColumnName("audio_codec").HasMaxLength(64);

        builder.Property(x => x.Bpm).HasColumnName("bpm");
        builder.Property(x => x.BpmConfidence).HasColumnName("bpm_confidence");
        builder.Property(x => x.IsLoop).HasColumnName("is_loop");

        builder.Property(x => x.MusicalKey).HasColumnName("musical_key").HasMaxLength(16);
        builder.Property(x => x.CamelotKey).HasColumnName("camelot_key").HasMaxLength(8);
        builder.Property(x => x.KeyConfidence).HasColumnName("key_confidence");

        builder.Property(x => x.Tags).HasColumnName("tags").HasColumnType("text[]").IsRequired();

        builder.Property(x => x.ProcessingStatus).HasColumnName("processing_status").HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.ProcessingError).HasColumnName("processing_error").HasMaxLength(2000);

        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        builder.Property(x => x.ProcessedAtUtc).HasColumnName("processed_at_utc");

        builder.Ignore(x => x.CompressionRatio);

        builder.HasOne(x => x.WatchedFolder)
            .WithMany(f => f.Samples)
            .HasForeignKey(x => x.WatchedFolderId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.Sha256Hash).IsUnique().HasDatabaseName("ix_samples_sha256_hash");
        builder.HasIndex(x => x.Bpm).HasDatabaseName("ix_samples_bpm");
        builder.HasIndex(x => x.MusicalKey).HasDatabaseName("ix_samples_musical_key");
        builder.HasIndex(x => x.CamelotKey).HasDatabaseName("ix_samples_camelot_key");
        builder.HasIndex(x => x.ProcessingStatus).HasDatabaseName("ix_samples_processing_status");
        builder.HasIndex(x => x.CreatedAtUtc).HasDatabaseName("ix_samples_created_at_utc");
        builder.HasIndex(x => x.SourceFilePath).HasDatabaseName("ix_samples_source_file_path");
        builder.HasIndex(x => x.Tags).HasMethod("gin").HasDatabaseName("ix_samples_tags_gin");
    }
}
