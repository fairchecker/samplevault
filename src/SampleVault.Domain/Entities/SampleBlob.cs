using SampleVault.Domain.Enums;

namespace SampleVault.Domain.Entities;

/// <summary>
/// Stores the compressed binary audio payload in a dedicated table with PostgreSQL STORAGE EXTERNAL
/// to avoid TOAST double-compression overhead and maximize decompression throughput.
/// </summary>
public sealed class SampleBlob
{
    public Guid SampleId { get; set; }
    public CompressionAlgorithm Algorithm { get; set; } = CompressionAlgorithm.Lz4;
    public long OriginalSizeBytes { get; set; }
    public long CompressedSizeBytes { get; set; }
    public byte[] CompressedData { get; set; } = [];
    public DateTimeOffset StoredAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public Sample Sample { get; set; } = null!;
}
