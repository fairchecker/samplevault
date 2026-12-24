using System.Buffers;
using System.IO.Compression;
using System.IO.Pipelines;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;

namespace SampleVault.Application.Services;

public sealed class SampleDownloadService(
    ISampleRepository sampleRepository,
    ICompressionService compressionService) : ISampleDownloadService
{
    private const int CopyBufferSize = 64 * 1024;

    public Task<SampleDownloadDescriptor?> GetDescriptorAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default) =>
        sampleRepository.GetDownloadDescriptorAsync(sampleId, cancellationToken);

    public async Task<(SampleDownloadDescriptor Descriptor, Stream DecompressedStream)?> OpenDecompressedStreamAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default)
    {
        var opened = await sampleRepository.OpenCompressedBlobStreamAsync(sampleId, cancellationToken);
        if (opened is null)
        {
            return null;
        }

        var (descriptor, compressedStream) = opened.Value;
        try
        {
            var decompressedStream = compressionService.CreateDecompressionStream(
                compressedStream,
                descriptor.CompressionAlgorithm,
                leaveOpen: false);

            return (descriptor, decompressedStream);
        }
        catch
        {
            await compressedStream.DisposeAsync();
            throw;
        }
    }

    public async Task StreamDecompressedRangeAsync(
        Guid sampleId,
        Stream destination,
        long startByte,
        long length,
        CancellationToken cancellationToken = default)
    {
        if (startByte < 0 || length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startByte), "Byte range start and length must be non-negative.");
        }

        var opened = await OpenDecompressedStreamAsync(sampleId, cancellationToken)
            ?? throw new KeyNotFoundException($"Sample '{sampleId}' was not found.");

        await using var decompressed = opened.DecompressedStream;

        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            // Fast sequential skip over leading bytes at multi-GB/s LZ4/Zstd speed
            var remainingToSkip = startByte;
            while (remainingToSkip > 0)
            {
                var toRead = (int)Math.Min(buffer.Length, remainingToSkip);
                var read = await decompressed.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
                if (read == 0)
                {
                    return;
                }

                remainingToSkip -= read;
            }

            var remainingToWrite = length;
            while (remainingToWrite > 0)
            {
                var toRead = (int)Math.Min(buffer.Length, remainingToWrite);
                var read = await decompressed.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                remainingToWrite -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task WriteBatchZipAsync(
        IReadOnlyCollection<Guid> sampleIds,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        // Stream ZIP through an in-memory bounded Pipe so ZipArchive header/footer writes never
        // invoke synchronous I/O directly against Kestrel's HttpResponse.Body.
        var pipe = new Pipe(new PipeOptions(
            pauseWriterThreshold: 256 * 1024,
            resumeWriterThreshold: 128 * 1024,
            useSynchronizationContext: false));

        var producerTask = Task.Run(async () =>
        {
            Exception? error = null;
            try
            {
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                using (var writerStream = pipe.Writer.AsStream(leaveOpen: true))
                using (var archive = new ZipArchive(writerStream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var sampleId in sampleIds.Distinct())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var opened = await OpenDecompressedStreamAsync(sampleId, cancellationToken);
                        if (opened is null)
                        {
                            continue;
                        }

                        var (descriptor, decompressedStream) = opened.Value;
                        await using (decompressedStream)
                        {
                            var entryName = MakeUniqueEntryName(descriptor.FileName, usedNames);
                            // NoCompression avoids wasting CPU re-compressing audio during rapid download
                            var entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression);
                            entry.LastWriteTime = descriptor.LastModifiedUtc;

                            await using var entryStream = entry.Open();
                            await decompressedStream.CopyToAsync(entryStream, CopyBufferSize, cancellationToken);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex;
                throw;
            }
            finally
            {
                await pipe.Writer.CompleteAsync(error);
            }
        }, cancellationToken);

        var consumerTask = pipe.Reader.CopyToAsync(destination, cancellationToken);

        await Task.WhenAll(producerTask, consumerTask);
        await pipe.Reader.CompleteAsync();
    }

    private static string MakeUniqueEntryName(string fileName, HashSet<string> usedNames)
    {
        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "sample.bin";
        }

        if (usedNames.Add(safeName))
        {
            return safeName;
        }

        var stem = Path.GetFileNameWithoutExtension(safeName);
        var ext = Path.GetExtension(safeName);
        var index = 2;

        while (true)
        {
            var candidate = $"{stem} ({index}){ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }

            index++;
        }
    }
}
