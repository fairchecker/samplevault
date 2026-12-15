namespace SampleVault.Application.Models;

public sealed record DecodedAudio(
    float[] MonoSamples,
    int AnalysisSampleRate,
    AudioMetadata Metadata);
