using SampleVault.Application.Models;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Application.Abstractions;

public interface IWaveformGenerator
{
    WaveformData Generate(ReadOnlySpan<float> monoSamples, int sampleRate, int bucketCount);
}

public interface IBpmDetector
{
    BpmEstimate? Detect(ReadOnlySpan<float> monoSamples, int sampleRate);
}

public interface IKeyDetector
{
    MusicalKey? Detect(ReadOnlySpan<float> monoSamples, int sampleRate);
}

public interface IAudioAnalysisPipeline
{
    Task<AudioAnalysisResult> AnalyzeAsync(
        Stream audioStream,
        string extension,
        CancellationToken cancellationToken = default);
}
