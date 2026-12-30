using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SampleVault.Infrastructure.Persistence.Migrations;

[DbContext(typeof(SampleVaultDbContext))]
[Migration("20261215193000_InitialCreate")]
public partial class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "watched_folders",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                include_subdirectories = table.Column<bool>(type: "boolean", nullable: false),
                is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                default_tags = table.Column<string[]>(type: "text[]", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_scanned_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_scan_files_found = table.Column<int>(type: "integer", nullable: false),
                last_scan_files_imported = table.Column<int>(type: "integer", nullable: false),
                last_scan_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_watched_folders", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "samples",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                original_file_name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                extension = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                sha256_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                original_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                compressed_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                compression_algorithm = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                source_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                source_file_path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                watched_folder_id = table.Column<Guid>(type: "uuid", nullable: true),
                duration_seconds = table.Column<double>(type: "double precision", nullable: true),
                sample_rate = table.Column<int>(type: "integer", nullable: true),
                channels = table.Column<int>(type: "integer", nullable: true),
                bit_depth = table.Column<int>(type: "integer", nullable: true),
                audio_codec = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                bpm = table.Column<double>(type: "double precision", nullable: true),
                bpm_confidence = table.Column<double>(type: "double precision", nullable: true),
                is_loop = table.Column<bool>(type: "boolean", nullable: true),
                musical_key = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                camelot_key = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                key_confidence = table.Column<double>(type: "double precision", nullable: true),
                tags = table.Column<string[]>(type: "text[]", nullable: false),
                processing_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                processing_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_samples", x => x.id);
                table.ForeignKey(
                    name: "FK_samples_watched_folders_watched_folder_id",
                    column: x => x.watched_folder_id,
                    principalTable: "watched_folders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "sample_blobs",
            columns: table => new
            {
                sample_id = table.Column<Guid>(type: "uuid", nullable: false),
                algorithm = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                original_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                compressed_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                compressed_data = table.Column<byte[]>(type: "bytea", nullable: false),
                stored_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sample_blobs", x => x.sample_id);
                table.ForeignKey(
                    name: "FK_sample_blobs_samples_sample_id",
                    column: x => x.sample_id,
                    principalTable: "samples",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sample_processing_jobs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sample_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                max_attempts = table.Column<int>(type: "integer", nullable: false),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                next_attempt_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                locked_until_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                worker_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sample_processing_jobs", x => x.id);
                table.ForeignKey(
                    name: "FK_sample_processing_jobs_samples_sample_id",
                    column: x => x.sample_id,
                    principalTable: "samples",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sample_waveforms",
            columns: table => new
            {
                sample_id = table.Column<Guid>(type: "uuid", nullable: false),
                bucket_count = table.Column<int>(type: "integer", nullable: false),
                peaks = table.Column<float[]>(type: "real[]", nullable: false),
                rms = table.Column<float[]>(type: "real[]", nullable: false),
                duration_seconds = table.Column<double>(type: "double precision", nullable: false),
                generated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sample_waveforms", x => x.sample_id);
                table.ForeignKey(
                    name: "FK_sample_waveforms_samples_sample_id",
                    column: x => x.sample_id,
                    principalTable: "samples",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Disable PostgreSQL TOAST re-compression on already LZ4/Zstd-compressed audio payloads
        // so streaming decompression reads raw chunks directly at maximum disk/memory bandwidth.
        migrationBuilder.Sql(
            "ALTER TABLE sample_blobs ALTER COLUMN compressed_data SET STORAGE EXTERNAL;");

        migrationBuilder.CreateIndex(
            name: "ix_watched_folders_path",
            table: "watched_folders",
            column: "path",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_samples_sha256_hash",
            table: "samples",
            column: "sha256_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_samples_bpm",
            table: "samples",
            column: "bpm");

        migrationBuilder.CreateIndex(
            name: "ix_samples_musical_key",
            table: "samples",
            column: "musical_key");

        migrationBuilder.CreateIndex(
            name: "ix_samples_camelot_key",
            table: "samples",
            column: "camelot_key");

        migrationBuilder.CreateIndex(
            name: "ix_samples_processing_status",
            table: "samples",
            column: "processing_status");

        migrationBuilder.CreateIndex(
            name: "ix_samples_created_at_utc",
            table: "samples",
            column: "created_at_utc");

        migrationBuilder.CreateIndex(
            name: "ix_samples_source_file_path",
            table: "samples",
            column: "source_file_path");

        migrationBuilder.CreateIndex(
            name: "ix_samples_tags_gin",
            table: "samples",
            column: "tags")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "IX_samples_watched_folder_id",
            table: "samples",
            column: "watched_folder_id");

        migrationBuilder.CreateIndex(
            name: "ix_processing_jobs_sample_id",
            table: "sample_processing_jobs",
            column: "sample_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_processing_jobs_claim",
            table: "sample_processing_jobs",
            columns: new[] { "status", "next_attempt_at_utc", "locked_until_utc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "sample_blobs");
        migrationBuilder.DropTable(name: "sample_processing_jobs");
        migrationBuilder.DropTable(name: "sample_waveforms");
        migrationBuilder.DropTable(name: "samples");
        migrationBuilder.DropTable(name: "watched_folders");
    }
}
