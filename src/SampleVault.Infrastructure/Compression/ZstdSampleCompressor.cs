using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Enums;
using ZstdSharp;

namespace SampleVault.Infrastructure.Compression;

/// <summary>
/// Zstandard streaming compressor providing stronger compression ratios on uncompressed PCM audio
/// while retaining >1 GB/s decompression speeds.
/// </summary>
public sealed class ZstdSampleCompressor(IOptions<CompressionOptions> options) : ISampleCompressor
{
    private const int StreamBufferSize = 64 * 1024;

    public CompressionAlgorithm Algorithm => CompressionAlgorithm.Zstd;

    private int GetCompressionLevel() => Math.Clamp(options.Value.ZstdLevel, 1, 19);

    public byte[] Compress(ReadOnlySpan<byte> source)
    {
        using var compressor = new Compressor(GetCompressionLevel());
        return compressor.Wrap(source).ToArray();
    }

    public byte[] Decompress(ReadOnlySpan<byte> compressed)
    {
        using var decompressor = new Decompressor();
        return decompressor.Unwrap(compressed).ToArray();
    }

    public async Task CompressAsync(Stream source, Stream destination, CancellationToken cancellationToken = default)
    {
        await using var compressionStream = new CompressionStream(
            destination,
            level: GetCompressionLevel(),
            bufferSize: StreamBufferSize,
            leaveOpen: true);

        await source.CopyToAsync(compressionStream, StreamBufferSize, cancellationToken);
        await compressionStream.FlushAsync(cancellationToken);
    }

    public Stream CreateDecompressionStream(Stream compressedStream, bool leaveOpen = false)
    {
        return new DecompressionStream(
            compressedStream,
            bufferSize: StreamBufferSize,
            leaveOpen: leaveOpen);
    }
}
