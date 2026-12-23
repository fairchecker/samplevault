using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;
using SampleVault.Application.Utilities;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.Application.Services;

public sealed class SampleIngestionService(
    ISampleRepository sampleRepository,
    ICompressionService compressionService,
    IProcessingQueue processingQueue,
    IOptions<AudioProcessingOptions> processingOptions,
    ILogger<SampleIngestionService> logger) : ISampleIngestionService
{
    public async Task<SampleIngestionResult> IngestAsync(
        SampleIngestionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            throw new ArgumentException("File name is required.", nameof(request));
        }

        var maxBytes = processingOptions.Value.MaxUploadSizeBytes;
        var (rawBytes, sha256Hex) = await ReadAndHashAsync(request.Content, maxBytes, cancellationToken);

        if (rawBytes.Length == 0)
        {
            throw new InvalidOperationException("Cannot ingest an empty audio file.");
        }

        // Content-addressed deduplication by SHA-256
        var existing = await sampleRepository.GetBySha256Async(sha256Hex, cancellationToken);
        if (existing is not null)
        {
            logger.LogDebug(
                "Skipping duplicate sample '{FileName}' (matches existing sample {SampleId} by SHA-256).",
                request.FileName,
                existing.Id);

            return new SampleIngestionResult(existing, IsDuplicate: true);
        }

        var algorithm = request.PreferredAlgorithm ?? compressionService.DefaultAlgorithm;
        var compressedBytes = compressionService.Compress(rawBytes, algorithm);

        var fileName = Path.GetFileName(request.FileName);
        var extension = AudioContentTypes.NormalizeExtension(fileName);
        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? Path.GetFileNameWithoutExtension(fileName)
            : request.DisplayName.Trim();

        var now = DateTimeOffset.UtcNow;
        var sampleId = Guid.NewGuid();

        var sample = new Sample
        {
            Id = sampleId,
            Name = displayName,
            OriginalFileName = fileName,
            Extension = extension,
            ContentType = AudioContentTypes.ResolveContentType(extension, request.ContentType),
            Sha256Hash = sha256Hex,
            OriginalSizeBytes = rawBytes.Length,
            CompressedSizeBytes = compressedBytes.Length,
            CompressionAlgorithm = algorithm,
            SourceType = request.SourceType,
            SourceFilePath = request.SourceFilePath,
            WatchedFolderId = request.WatchedFolderId,
            Tags = AudioContentTypes.NormalizeTags(request.Tags),
            ProcessingStatus = ProcessingStatus.Pending,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var blob = new SampleBlob
        {
            SampleId = sampleId,
            Algorithm = algorithm,
            OriginalSizeBytes = rawBytes.Length,
            CompressedSizeBytes = compressedBytes.Length,
            CompressedData = compressedBytes,
            StoredAtUtc = now
        };

        var job = new SampleProcessingJob
        {
            Id = Guid.NewGuid(),
            SampleId = sampleId,
            Status = ProcessingStatus.Pending,
            AttemptCount = 0,
            MaxAttempts = Math.Max(1, processingOptions.Value.MaxRetryAttempts),
            CreatedAtUtc = now,
            NextAttemptAtUtc = now
        };

        await sampleRepository.AddSampleWithBlobAndJobAsync(sample, blob, job, cancellationToken);
        processingQueue.NotifyNewWork(sampleId);

        logger.LogInformation(
            "Ingested sample {SampleId} ('{Name}', {OriginalBytes} B -> {CompressedBytes} B via {Codec}, ratio {Ratio:P1}).",
            sampleId,
            sample.Name,
            sample.OriginalSizeBytes,
            sample.CompressedSizeBytes,
            algorithm,
            sample.CompressionRatio);

        return new SampleIngestionResult(sample, IsDuplicate: false);
    }

    private static async Task<(byte[] RawBytes, string Sha256Hex)> ReadAndHashAsync(
        Stream source,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var memory = new MemoryStream();
        var buffer = new byte[64 * 1024];
        long totalRead = 0;

        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                throw new InvalidOperationException(
                    $"Audio file exceeds maximum allowed size of {maxBytes / (1024 * 1024)} MB.");
            }

            sha256.AppendData(buffer, 0, read);
            memory.Write(buffer, 0, read);
        }

        var hashBytes = sha256.GetHashAndReset();
        var hashHex = Convert.ToHexStringLower(hashBytes);
        return (memory.ToArray(), hashHex);
    }
}
