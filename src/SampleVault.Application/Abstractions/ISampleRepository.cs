using SampleVault.Application.Models;
using SampleVault.Domain.Entities;

namespace SampleVault.Application.Abstractions;

public interface ISampleRepository
{
    Task<Sample?> GetByIdAsync(Guid id, bool includeWaveform = false, CancellationToken cancellationToken = default);
    Task<Sample?> GetBySha256Async(string sha256Hash, CancellationToken cancellationToken = default);
    Task<Sample?> GetBySourceFilePathAsync(string sourceFilePath, CancellationToken cancellationToken = default);
    Task<SampleWaveform?> GetWaveformAsync(Guid sampleId, CancellationToken cancellationToken = default);
    Task<SampleDownloadDescriptor?> GetDownloadDescriptorAsync(Guid sampleId, CancellationToken cancellationToken = default);

    Task<PagedResult<Sample>> QueryAsync(SampleQueryFilter filter, CancellationToken cancellationToken = default);

    Task AddSampleWithBlobAndJobAsync(
        Sample sample,
        SampleBlob blob,
        SampleProcessingJob job,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(Sample sample, CancellationToken cancellationToken = default);

    Task SaveAnalysisResultAsync(
        Guid sampleId,
        AudioAnalysisResult analysisResult,
        CancellationToken cancellationToken = default);

    Task MarkProcessingFailedAsync(
        Guid sampleId,
        string errorMessage,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a sequential-access stream over PostgreSQL's sample_blobs.compressed_data column
    /// without buffering the entire payload in memory.
    /// </summary>
    Task<(SampleDownloadDescriptor Descriptor, Stream CompressedStream)?> OpenCompressedBlobStreamAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default);

    Task<LibraryStats> GetLibraryStatsAsync(CancellationToken cancellationToken = default);
}
