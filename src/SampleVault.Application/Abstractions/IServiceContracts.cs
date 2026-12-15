using SampleVault.Application.Models;

namespace SampleVault.Application.Abstractions;

public interface ISampleIngestionService
{
    Task<SampleIngestionResult> IngestAsync(
        SampleIngestionRequest request,
        CancellationToken cancellationToken = default);
}

public interface ISampleDownloadService
{
    Task<SampleDownloadDescriptor?> GetDescriptorAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default);

    Task<(SampleDownloadDescriptor Descriptor, Stream DecompressedStream)?> OpenDecompressedStreamAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default);

    Task StreamDecompressedRangeAsync(
        Guid sampleId,
        Stream destination,
        long startByte,
        long length,
        CancellationToken cancellationToken = default);

    Task WriteBatchZipAsync(
        IReadOnlyCollection<Guid> sampleIds,
        Stream destination,
        CancellationToken cancellationToken = default);
}

public interface IFolderScannerService
{
    Task<FolderScanSummary> ScanFolderAsync(Guid folderId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FolderScanSummary>> ScanAllEnabledFoldersAsync(CancellationToken cancellationToken = default);
    Task EnsureSeedFoldersAsync(CancellationToken cancellationToken = default);
    Task<bool> TryImportSingleFileAsync(
        Guid folderId,
        string filePath,
        string[] defaultTags,
        CancellationToken cancellationToken = default);
}
