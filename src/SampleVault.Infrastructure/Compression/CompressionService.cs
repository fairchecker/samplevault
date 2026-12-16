using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Enums;

namespace SampleVault.Infrastructure.Compression;

public sealed class CompressionService : ICompressionService
{
    private readonly IReadOnlyDictionary<CompressionAlgorithm, ISampleCompressor> _compressors;
    private readonly IOptionsMonitor<CompressionOptions> _options;

    public CompressionService(
        IEnumerable<ISampleCompressor> compressors,
        IOptionsMonitor<CompressionOptions> options)
    {
        _compressors = compressors.ToDictionary(c => c.Algorithm);
        _options = options;
    }

    public CompressionAlgorithm DefaultAlgorithm => _options.CurrentValue.DefaultAlgorithm;

    public ISampleCompressor GetCompressor(CompressionAlgorithm algorithm)
    {
        if (_compressors.TryGetValue(algorithm, out var compressor))
        {
            return compressor;
        }

        throw new NotSupportedException($"Compression algorithm '{algorithm}' is not registered.");
    }

    public byte[] Compress(ReadOnlySpan<byte> source, CompressionAlgorithm? algorithm = null) =>
        GetCompressor(algorithm ?? DefaultAlgorithm).Compress(source);

    public byte[] Decompress(ReadOnlySpan<byte> compressed, CompressionAlgorithm algorithm) =>
        GetCompressor(algorithm).Decompress(compressed);

    public Task CompressAsync(
        Stream source,
        Stream destination,
        CompressionAlgorithm? algorithm = null,
        CancellationToken cancellationToken = default) =>
        GetCompressor(algorithm ?? DefaultAlgorithm).CompressAsync(source, destination, cancellationToken);

    public Stream CreateDecompressionStream(
        Stream compressedStream,
        CompressionAlgorithm algorithm,
        bool leaveOpen = false) =>
        GetCompressor(algorithm).CreateDecompressionStream(compressedStream, leaveOpen);
}
