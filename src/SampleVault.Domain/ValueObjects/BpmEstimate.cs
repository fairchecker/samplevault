namespace SampleVault.Domain.ValueObjects;

public sealed record BpmEstimate(
    double Bpm,
    double Confidence,
    bool IsLoop);
