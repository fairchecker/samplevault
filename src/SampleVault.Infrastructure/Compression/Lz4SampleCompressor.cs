using K4os.Compression.LZ4;
using K4os.Compression.LZ4.Streams;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Enums;

namespace SampleVault.Infrastructure.Compression;

/// <summary>
/// High-throughput LZ4 frame compressor optimized for multi-GB/s streaming decompression.
/// </summary>
public sealed class Lz4SampleCompressor(IOptions<CompressionOptions> options) : ISampleCompressor
{
    private const int StreamBufferSize = 64 * 1024;

    public CompressionAlgorithm Algorithm => CompressionAlgorithm.Lz4;

    private LZ4EncoderSettings CreateEncoderSettings() => new()
    {
        CompressionLevel = options.Value.Lz4FastMode ? LZ4Level.L00_FAST : LZ4Level.L04_HC,
        ChainBlocks = true,
        ContentChecksum = false,
        BlockChecksum = false
    };

    public byte[] Compress(ReadOnlySpan<byte> source)
    {
        using var output = new MemoryStream(Math.Max(256, source.Length / 2));
        using (var encoder = LZ4Stream.Encode(output, CreateEncoderSettings(), leaveOpen: true))
        {
            encoder.Write(source);
        }

        return output.ToArray();
    }

    public byte[] Decompress(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray(), writable: false);
        using var decoder = LZ4Stream.Decode(input, settings: null, leaveOpen: false);
        using var output = new MemoryStream(Math.Max(256, compressed.Length * 2));
        decoder.CopyTo(output, StreamBufferSize);
        return output.ToArray();
    }

    public async Task CompressAsync(Stream source, Stream destination, CancellationToken cancellationToken = default)
    {
        await using var encoder = LZ4Stream.Encode(destination, CreateEncoderSettings(), leaveOpen: true);
        await source.CopyToAsync(encoder, StreamBufferSize, cancellationToken);
        await encoder.FlushAsync(cancellationToken);
    }

    public Stream CreateDecompressionStream(Stream compressedStream, bool leaveOpen = false)
    {
        return LZ4Stream.Decode(compressedStream, settings: null, leaveOpen: leaveOpen);
    }
}
