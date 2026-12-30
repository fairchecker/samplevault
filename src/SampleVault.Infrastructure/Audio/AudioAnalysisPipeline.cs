using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;

namespace SampleVault.Infrastructure.Audio;

/// <summary>
/// Decodes an audio stream once into normalized mono PCM and runs Waveform, BPM, and Musical Key
/// DSP analyzers concurrently in parallel.
/// </summary>
public sealed class AudioAnalysisPipeline(
    IAudioDecoder audioDecoder,
    IWaveformGenerator waveformGenerator,
    IBpmDetector bpmDetector,
    IKeyDetector keyDetector,
    IOptions<AudioProcessingOptions> options) : IAudioAnalysisPipeline
{
    public async Task<AudioAnalysisResult> AnalyzeAsync(
        Stream audioStream,
        string extension,
        CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var decoded = await audioDecoder.DecodeAsync(
            audioStream,
            extension,
            opts.AnalysisSampleRate,
            cancellationToken);

        var mono = decoded.MonoSamples;
        var sampleRate = decoded.AnalysisSampleRate;
        var buckets = opts.WaveformBuckets;

        // Execute all three independent DSP stages concurrently on the shared read-only PCM buffer
        var waveformTask = Task.Run(
            () => waveformGenerator.Generate(mono, sampleRate, buckets),
            cancellationToken);

        var bpmTask = Task.Run(
            () => bpmDetector.Detect(mono, sampleRate),
            cancellationToken);

        var keyTask = Task.Run(
            () => keyDetector.Detect(mono, sampleRate),
            cancellationToken);

        await Task.WhenAll(waveformTask, bpmTask, keyTask);

        return new AudioAnalysisResult(
            Metadata: decoded.Metadata,
            Waveform: waveformTask.Result,
            Bpm: bpmTask.Result,
            Key: keyTask.Result);
    }
}
