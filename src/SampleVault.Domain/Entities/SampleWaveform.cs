namespace SampleVault.Domain.Entities;

public sealed class SampleWaveform
{
    public Guid SampleId { get; set; }
    public int BucketCount { get; set; }
    public float[] Peaks { get; set; } = [];
    public float[] Rms { get; set; } = [];
    public double DurationSeconds { get; set; }
    public DateTimeOffset GeneratedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public Sample Sample { get; set; } = null!;
}
