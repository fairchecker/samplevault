using SampleVault.Domain.Enums;

namespace SampleVault.Application.Options;

public sealed class CompressionOptions
{
    public const string SectionName = "Compression";

    /// <summary>
    /// Default algorithm for newly ingested samples. Existing samples always decompress
    /// using the codec recorded in sample_blobs.algorithm.
    /// </summary>
    public CompressionAlgorithm DefaultAlgorithm { get; set; } = CompressionAlgorithm.Lz4;

    /// <summary>
    /// LZ4 compression mode: true uses Fast (L00) for peak ingestion speed; false uses HC (L04) for slightly better ratio
    /// while maintaining identical multi-GB/s decompression speed.
    /// </summary>
    public bool Lz4FastMode { get; set; } = true;

    /// <summary>
    /// Zstandard compression level (1..19). Level 3 provides strong WAV compression with >1 GB/s decompression speed.
    /// </summary>
    public int ZstdLevel { get; set; } = 3;
}
