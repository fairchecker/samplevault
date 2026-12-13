using SampleVault.Domain.Enums;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Domain.Entities;

public sealed class Sample
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public string Sha256Hash { get; set; } = string.Empty;

    public long OriginalSizeBytes { get; set; }
    public long CompressedSizeBytes { get; set; }
    public CompressionAlgorithm CompressionAlgorithm { get; set; } = CompressionAlgorithm.Lz4;

    public SampleSourceType SourceType { get; set; } = SampleSourceType.ApiUpload;
    public string? SourceFilePath { get; set; }
    public Guid? WatchedFolderId { get; set; }
    public WatchedFolder? WatchedFolder { get; set; }

    public double? DurationSeconds { get; set; }
    public int? SampleRate { get; set; }
    public int? Channels { get; set; }
    public int? BitDepth { get; set; }
    public string? AudioCodec { get; set; }

    public double? Bpm { get; set; }
    public double? BpmConfidence { get; set; }
    public bool? IsLoop { get; set; }

    public string? MusicalKey { get; set; }
    public string? CamelotKey { get; set; }
    public double? KeyConfidence { get; set; }

    public string[] Tags { get; set; } = [];

    public ProcessingStatus ProcessingStatus { get; set; } = ProcessingStatus.Pending;
    public string? ProcessingError { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAtUtc { get; set; }

    public SampleBlob? Blob { get; set; }
    public SampleWaveform? Waveform { get; set; }
    public SampleProcessingJob? ProcessingJob { get; set; }

    public double CompressionRatio =>
        OriginalSizeBytes > 0
            ? Math.Round((double)CompressedSizeBytes / OriginalSizeBytes, 4)
            : 1.0;

    public void ApplyAnalysisResult(
        double durationSeconds,
        int sampleRate,
        int channels,
        int? bitDepth,
        string? audioCodec,
        BpmEstimate? bpm,
        MusicalKey? key,
        DateTimeOffset processedAtUtc)
    {
        DurationSeconds = Math.Round(durationSeconds, 4);
        SampleRate = sampleRate;
        Channels = channels;
        BitDepth = bitDepth;
        AudioCodec = audioCodec;

        if (bpm is not null)
        {
            Bpm = Math.Round(bpm.Bpm, 2);
            BpmConfidence = Math.Round(bpm.Confidence, 4);
            IsLoop = bpm.IsLoop;
        }
        else
        {
            Bpm = null;
            BpmConfidence = null;
            IsLoop = false;
        }

        if (key is not null)
        {
            MusicalKey = key.Notation;
            CamelotKey = key.CamelotCode;
            KeyConfidence = Math.Round(key.Confidence, 4);
        }
        else
        {
            MusicalKey = null;
            CamelotKey = null;
            KeyConfidence = null;
        }

        ProcessingStatus = ProcessingStatus.Completed;
        ProcessingError = null;
        ProcessedAtUtc = processedAtUtc;
        UpdatedAtUtc = processedAtUtc;
    }

    public void MarkProcessingFailed(string error, DateTimeOffset timestampUtc)
    {
        ProcessingStatus = ProcessingStatus.Failed;
        ProcessingError = error.Length > 2000 ? error[..2000] : error;
        UpdatedAtUtc = timestampUtc;
    }
}
