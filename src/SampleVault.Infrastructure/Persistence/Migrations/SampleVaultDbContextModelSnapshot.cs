using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SampleVault.Infrastructure.Persistence.Migrations;

[DbContext(typeof(SampleVaultDbContext))]
partial class SampleVaultDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasAnnotation("ProductVersion", "10.0.0")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);

        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("SampleVault.Domain.Entities.Sample", b =>
        {
            b.Property<Guid>("Id").ValueGeneratedOnAdd().HasColumnType("uuid").HasColumnName("id");
            b.Property<string>("AudioCodec").HasMaxLength(64).HasColumnType("character varying(64)").HasColumnName("audio_codec");
            b.Property<int?>("BitDepth").HasColumnType("integer").HasColumnName("bit_depth");
            b.Property<double?>("Bpm").HasColumnType("double precision").HasColumnName("bpm");
            b.Property<double?>("BpmConfidence").HasColumnType("double precision").HasColumnName("bpm_confidence");
            b.Property<string>("CamelotKey").HasMaxLength(8).HasColumnType("character varying(8)").HasColumnName("camelot_key");
            b.Property<int?>("Channels").HasColumnType("integer").HasColumnName("channels");
            b.Property<long>("CompressedSizeBytes").HasColumnType("bigint").HasColumnName("compressed_size_bytes");
            b.Property<string>("CompressionAlgorithm").IsRequired().HasMaxLength(16).HasColumnType("character varying(16)").HasColumnName("compression_algorithm");
            b.Property<string>("ContentType").IsRequired().HasMaxLength(128).HasColumnType("character varying(128)").HasColumnName("content_type");
            b.Property<DateTimeOffset>("CreatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("created_at_utc");
            b.Property<double?>("DurationSeconds").HasColumnType("double precision").HasColumnName("duration_seconds");
            b.Property<string>("Extension").IsRequired().HasMaxLength(32).HasColumnType("character varying(32)").HasColumnName("extension");
            b.Property<bool?>("IsLoop").HasColumnType("boolean").HasColumnName("is_loop");
            b.Property<double?>("KeyConfidence").HasColumnType("double precision").HasColumnName("key_confidence");
            b.Property<string>("MusicalKey").HasMaxLength(16).HasColumnType("character varying(16)").HasColumnName("musical_key");
            b.Property<string>("Name").IsRequired().HasMaxLength(256).HasColumnType("character varying(256)").HasColumnName("name");
            b.Property<string>("OriginalFileName").IsRequired().HasMaxLength(512).HasColumnType("character varying(512)").HasColumnName("original_file_name");
            b.Property<long>("OriginalSizeBytes").HasColumnType("bigint").HasColumnName("original_size_bytes");
            b.Property<DateTimeOffset?>("ProcessedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("processed_at_utc");
            b.Property<string>("ProcessingError").HasMaxLength(2000).HasColumnType("character varying(2000)").HasColumnName("processing_error");
            b.Property<string>("ProcessingStatus").IsRequired().HasMaxLength(24).HasColumnType("character varying(24)").HasColumnName("processing_status");
            b.Property<int?>("SampleRate").HasColumnType("integer").HasColumnName("sample_rate");
            b.Property<string>("Sha256Hash").IsRequired().HasMaxLength(64).HasColumnType("character varying(64)").HasColumnName("sha256_hash");
            b.Property<string>("SourceFilePath").HasMaxLength(1024).HasColumnType("character varying(1024)").HasColumnName("source_file_path");
            b.Property<string>("SourceType").IsRequired().HasMaxLength(32).HasColumnType("character varying(32)").HasColumnName("source_type");
            b.Property<string[]>("Tags").IsRequired().HasColumnType("text[]").HasColumnName("tags");
            b.Property<DateTimeOffset>("UpdatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("updated_at_utc");
            b.Property<Guid?>("WatchedFolderId").HasColumnType("uuid").HasColumnName("watched_folder_id");

            b.HasKey("Id");
            b.HasIndex("Bpm").HasDatabaseName("ix_samples_bpm");
            b.HasIndex("CamelotKey").HasDatabaseName("ix_samples_camelot_key");
            b.HasIndex("CreatedAtUtc").HasDatabaseName("ix_samples_created_at_utc");
            b.HasIndex("MusicalKey").HasDatabaseName("ix_samples_musical_key");
            b.HasIndex("ProcessingStatus").HasDatabaseName("ix_samples_processing_status");
            b.HasIndex("Sha256Hash").IsUnique().HasDatabaseName("ix_samples_sha256_hash");
            b.HasIndex("SourceFilePath").HasDatabaseName("ix_samples_source_file_path");
            var tagsIndex = b.HasIndex("Tags").HasDatabaseName("ix_samples_tags_gin");
            NpgsqlIndexBuilderExtensions.HasMethod(tagsIndex, "gin");
            b.HasIndex("WatchedFolderId");
            b.ToTable("samples", (string)null);
        });

        modelBuilder.Entity("SampleVault.Domain.Entities.SampleBlob", b =>
        {
            b.Property<Guid>("SampleId").HasColumnType("uuid").HasColumnName("sample_id");
            b.Property<string>("Algorithm").IsRequired().HasMaxLength(16).HasColumnType("character varying(16)").HasColumnName("algorithm");
            b.Property<byte[]>("CompressedData").IsRequired().HasColumnType("bytea").HasColumnName("compressed_data");
            b.Property<long>("CompressedSizeBytes").HasColumnType("bigint").HasColumnName("compressed_size_bytes");
            b.Property<long>("OriginalSizeBytes").HasColumnType("bigint").HasColumnName("original_size_bytes");
            b.Property<DateTimeOffset>("StoredAtUtc").HasColumnType("timestamp with time zone").HasColumnName("stored_at_utc");
            b.HasKey("SampleId");
            b.ToTable("sample_blobs", (string)null);
        });

        modelBuilder.Entity("SampleVault.Domain.Entities.SampleProcessingJob", b =>
        {
            b.Property<Guid>("Id").ValueGeneratedOnAdd().HasColumnType("uuid").HasColumnName("id");
            b.Property<int>("AttemptCount").HasColumnType("integer").HasColumnName("attempt_count");
            b.Property<DateTimeOffset?>("CompletedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("completed_at_utc");
            b.Property<DateTimeOffset>("CreatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("created_at_utc");
            b.Property<string>("LastError").HasMaxLength(2000).HasColumnType("character varying(2000)").HasColumnName("last_error");
            b.Property<DateTimeOffset?>("LockedUntilUtc").HasColumnType("timestamp with time zone").HasColumnName("locked_until_utc");
            b.Property<int>("MaxAttempts").HasColumnType("integer").HasColumnName("max_attempts");
            b.Property<DateTimeOffset>("NextAttemptAtUtc").HasColumnType("timestamp with time zone").HasColumnName("next_attempt_at_utc");
            b.Property<Guid>("SampleId").HasColumnType("uuid").HasColumnName("sample_id");
            b.Property<string>("Status").IsRequired().HasMaxLength(24).HasColumnType("character varying(24)").HasColumnName("status");
            b.Property<string>("WorkerId").HasMaxLength(128).HasColumnType("character varying(128)").HasColumnName("worker_id");
            b.HasKey("Id");
            b.HasIndex("SampleId").IsUnique().HasDatabaseName("ix_processing_jobs_sample_id");
            b.HasIndex("Status", "NextAttemptAtUtc", "LockedUntilUtc").HasDatabaseName("ix_processing_jobs_claim");
            b.ToTable("sample_processing_jobs", (string)null);
        });

        modelBuilder.Entity("SampleVault.Domain.Entities.SampleWaveform", b =>
        {
            b.Property<Guid>("SampleId").HasColumnType("uuid").HasColumnName("sample_id");
            b.Property<int>("BucketCount").HasColumnType("integer").HasColumnName("bucket_count");
            b.Property<double>("DurationSeconds").HasColumnType("double precision").HasColumnName("duration_seconds");
            b.Property<DateTimeOffset>("GeneratedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("generated_at_utc");
            b.Property<float[]>("Peaks").IsRequired().HasColumnType("real[]").HasColumnName("peaks");
            b.Property<float[]>("Rms").IsRequired().HasColumnType("real[]").HasColumnName("rms");
            b.HasKey("SampleId");
            b.ToTable("sample_waveforms", (string)null);
        });

        modelBuilder.Entity("SampleVault.Domain.Entities.WatchedFolder", b =>
        {
            b.Property<Guid>("Id").ValueGeneratedOnAdd().HasColumnType("uuid").HasColumnName("id");
            b.Property<DateTimeOffset>("CreatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("created_at_utc");
            b.Property<string[]>("DefaultTags").IsRequired().HasColumnType("text[]").HasColumnName("default_tags");
            b.Property<bool>("IncludeSubdirectories").HasColumnType("boolean").HasColumnName("include_subdirectories");
            b.Property<bool>("IsEnabled").HasColumnType("boolean").HasColumnName("is_enabled");
            b.Property<string>("LastScanError").HasMaxLength(2000).HasColumnType("character varying(2000)").HasColumnName("last_scan_error");
            b.Property<int>("LastScanFilesFound").HasColumnType("integer").HasColumnName("last_scan_files_found");
            b.Property<int>("LastScanFilesImported").HasColumnType("integer").HasColumnName("last_scan_files_imported");
            b.Property<DateTimeOffset?>("LastScannedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("last_scanned_at_utc");
            b.Property<string>("Name").IsRequired().HasMaxLength(256).HasColumnType("character varying(256)").HasColumnName("name");
            b.Property<string>("Path").IsRequired().HasMaxLength(1024).HasColumnType("character varying(1024)").HasColumnName("path");
            b.HasKey("Id");
            b.HasIndex("Path").IsUnique().HasDatabaseName("ix_watched_folders_path");
            b.ToTable("watched_folders", (string)null);
        });
    }
}
