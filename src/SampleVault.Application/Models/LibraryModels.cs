using SampleVault.Domain.Enums;

namespace SampleVault.Application.Models;

public sealed record SampleDownloadDescriptor(
    Guid SampleId,
    string FileName,
    string ContentType,
    string Sha256Hash,
    long OriginalSizeBytes,
    long CompressedSizeBytes,
    CompressionAlgorithm CompressionAlgorithm,
    DateTimeOffset LastModifiedUtc);

public sealed record LibraryStats(
    int TotalSamples,
    int PendingSamples,
    int ProcessingSamples,
    int CompletedSamples,
    int FailedSamples,
    long TotalOriginalBytes,
    long TotalCompressedBytes,
    long SavedBytes,
    double AverageCompressionRatio,
    int WatchedFoldersCount,
    CompressionAlgorithm ActiveDefaultCodec,
    IReadOnlyDictionary<string, int> ByCodec,
    IReadOnlyDictionary<string, int> ByExtension);

public sealed record FolderScanSummary(
    Guid FolderId,
    string FolderPath,
    int FilesFound,
    int FilesImported,
    int DuplicatesSkipped,
    int ErrorsCount,
    string? ErrorMessage);
