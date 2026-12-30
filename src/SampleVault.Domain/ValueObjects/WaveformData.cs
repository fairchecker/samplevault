namespace SampleVault.Domain.ValueObjects;

public sealed record WaveformData(
    int BucketCount,
    float[] Peaks,
    float[] Rms,
    double DurationSeconds);
