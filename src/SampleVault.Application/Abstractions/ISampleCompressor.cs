using SampleVault.Domain.Enums;

namespace SampleVault.Application.Abstractions;

public interface ISampleCompressor
{
    CompressionAlgorithm Algorithm { get; }

    byte[] Compress(ReadOnlySpan<byte> source);
    byte[] Decompress(ReadOnlySpan<byte> compressed);

    /// <summary>
    /// Compresses from <paramref name="source"/> into <paramref name="destination"/> using streaming buffers.
    /// </summary>
    Task CompressAsync(Stream source, Stream destination, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wraps a compressed readable stream in a high-speed streaming decompression stream.
    /// </summary>
    Stream CreateDecompressionStream(Stream compressedStream, bool leaveOpen = false);
}
