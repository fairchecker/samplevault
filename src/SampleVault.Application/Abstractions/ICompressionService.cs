using SampleVault.Domain.Enums;

namespace SampleVault.Application.Abstractions;

public interface ICompressionService
{
    CompressionAlgorithm DefaultAlgorithm { get; }

    ISampleCompressor GetCompressor(CompressionAlgorithm algorithm);

    byte[] Compress(ReadOnlySpan<byte> source, CompressionAlgorithm? algorithm = null);
    byte[] Decompress(ReadOnlySpan<byte> compressed, CompressionAlgorithm algorithm);

    Task CompressAsync(
        Stream source,
        Stream destination,
        CompressionAlgorithm? algorithm = null,
        CancellationToken cancellationToken = default);

    Stream CreateDecompressionStream(
        Stream compressedStream,
        CompressionAlgorithm algorithm,
        bool leaveOpen = false);
}
