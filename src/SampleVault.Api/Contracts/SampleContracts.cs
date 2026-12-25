using System.ComponentModel.DataAnnotations;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.Api.Contracts;

public sealed record SampleResponse(
    Guid Id,
    string Name,
    string OriginalFileName,
    string Extension,
    string ContentType,
    string Sha256Hash,
    long OriginalSizeBytes,
    long CompressedSizeBytes,
    CompressionAlgorithm CompressionAlgorithm,
    double CompressionRatio,
    SampleSourceType SourceType,
    string? SourceFilePath,
    Guid? WatchedFolderId,
    double? DurationSeconds,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    string? AudioCodec,
    double? Bpm,
    double? BpmConfidence,
    bool? IsLoop,
    string? MusicalKey,
    string? CamelotKey,
    double? KeyConfidence,
    string[] Tags,
    ProcessingStatus ProcessingStatus,
    string? ProcessingError,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? ProcessedAtUtc,
    string DownloadUrl,
    string StreamUrl,
    string WaveformUrl,
    WaveformResponse? Waveform = null)
{
    public static SampleResponse FromEntity(Sample sample, bool includeWaveform = false) =>
        new(
            Id: sample.Id,
            Name: sample.Name,
            OriginalFileName: sample.OriginalFileName,
            Extension: sample.Extension,
            ContentType: sample.ContentType,
            Sha256Hash: sample.Sha256Hash,
            OriginalSizeBytes: sample.OriginalSizeBytes,
            CompressedSizeBytes: sample.CompressedSizeBytes,
            CompressionAlgorithm: sample.CompressionAlgorithm,
            CompressionRatio: sample.CompressionRatio,
            SourceType: sample.SourceType,
            SourceFilePath: sample.SourceFilePath,
            WatchedFolderId: sample.WatchedFolderId,
            DurationSeconds: sample.DurationSeconds,
            SampleRate: sample.SampleRate,
            Channels: sample.Channels,
            BitDepth: sample.BitDepth,
            AudioCodec: sample.AudioCodec,
            Bpm: sample.Bpm,
            BpmConfidence: sample.BpmConfidence,
            IsLoop: sample.IsLoop,
            MusicalKey: sample.MusicalKey,
            CamelotKey: sample.CamelotKey,
            KeyConfidence: sample.KeyConfidence,
            Tags: sample.Tags,
            ProcessingStatus: sample.ProcessingStatus,
            ProcessingError: sample.ProcessingError,
            CreatedAtUtc: sample.CreatedAtUtc,
            UpdatedAtUtc: sample.UpdatedAtUtc,
            ProcessedAtUtc: sample.ProcessedAtUtc,
            DownloadUrl: $"/api/v1/samples/{sample.Id}/download",
            StreamUrl: $"/api/v1/samples/{sample.Id}/stream",
            WaveformUrl: $"/api/v1/samples/{sample.Id}/waveform",
            Waveform: includeWaveform && sample.Waveform is not null
                ? WaveformResponse.FromEntity(sample.Waveform)
                : null);
}

public sealed record WaveformResponse(
    Guid SampleId,
    int BucketCount,
    double DurationSeconds,
    float[] Peaks,
    float[] Rms,
    DateTimeOffset GeneratedAtUtc)
{
    public static WaveformResponse FromEntity(SampleWaveform waveform) =>
        new(
            waveform.SampleId,
            waveform.BucketCount,
            waveform.DurationSeconds,
            waveform.Peaks,
            waveform.Rms,
            waveform.GeneratedAtUtc);
}

public sealed record UpdateSampleRequest(
    [MaxLength(256)] string? Name,
    string[]? Tags);

public sealed record BatchUploadItemResult(
    string FileName,
    bool IsDuplicate,
    SampleResponse? Sample,
    string? Error);

public sealed record BatchUploadResponse(
    int TotalFiles,
    int UploadedCount,
    int DuplicateCount,
    int FailedCount,
    IReadOnlyList<BatchUploadItemResult> Items);

public sealed record BatchDownloadRequest(
    [Required, MinLength(1), MaxLength(100)] Guid[] SampleIds);
