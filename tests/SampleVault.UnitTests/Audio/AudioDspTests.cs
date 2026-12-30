using Microsoft.Extensions.Options;
using SampleVault.Application.Options;
using SampleVault.Domain.Enums;
using SampleVault.Infrastructure.Audio;
using SampleVault.Infrastructure.Audio.Dsp;

namespace SampleVault.UnitTests.Audio;

public sealed class AudioDspTests
{
    [Fact]
    public void WaveAudioDecoder_Decodes16BitStereoAndDownmixesToMono()
    {
        const int sampleRate = 44100;
        const int frames = 4410; // 0.1s
        var interleaved = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            interleaved[i * 2] = 0.6f;     // Left
            interleaved[i * 2 + 1] = 0.2f; // Right -> mono average = 0.4f
        }

        var wavBytes = SyntheticAudioBuilder.CreateWav16BitPcm(interleaved, sampleRate, channels: 2);
        var decoder = new WaveAudioDecoder();

        var decoded = decoder.DecodeBytes(wavBytes, targetSampleRate: 44100);

        Assert.Equal(44100, decoded.Metadata.SampleRate);
        Assert.Equal(2, decoded.Metadata.Channels);
        Assert.Equal(16, decoded.Metadata.BitDepth);
        Assert.InRange(decoded.Metadata.DurationSeconds, 0.099, 0.101);
        Assert.Equal(frames, decoded.MonoSamples.Length);
        Assert.InRange(decoded.MonoSamples[100], 0.39f, 0.41f);
    }

    [Fact]
    public void WaveAudioDecoder_Decodes32BitFloatAndResamples()
    {
        var samples = new float[48000]; // 1.0s at 48kHz
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * 440.0f * i / 48000.0f);
        }

        var wavBytes = SyntheticAudioBuilder.CreateWav32BitFloat(samples, sampleRate: 48000, channels: 1);
        var decoder = new WaveAudioDecoder();

        var decoded = decoder.DecodeBytes(wavBytes, targetSampleRate: 44100);

        Assert.Equal(48000, decoded.Metadata.SampleRate);
        Assert.Equal(32, decoded.Metadata.BitDepth);
        Assert.Equal("pcm_f32le", decoded.Metadata.AudioCodec);
        Assert.Equal(44100, decoded.AnalysisSampleRate);
        Assert.InRange(decoded.MonoSamples.Length, 44095, 44105);
    }

    [Fact]
    public void WaveformGenerator_ProducesNormalizedPeaksAndRms()
    {
        var samples = new float[44100];
        for (var i = 0; i < samples.Length; i++)
        {
            var env = i < 22050 ? 0.5f : 0.25f;
            samples[i] = env * MathF.Sin(2.0f * MathF.PI * 440.0f * i / 44100.0f);
        }

        var generator = new WaveformGenerator();
        var waveform = generator.Generate(samples, 44100, bucketCount: 128);

        Assert.Equal(128, waveform.BucketCount);
        Assert.Equal(128, waveform.Peaks.Length);
        Assert.Equal(128, waveform.Rms.Length);
        Assert.InRange(waveform.DurationSeconds, 0.99, 1.01);
        // Normalized maximum peak should be 1.0 in first half and ~0.5 in second half
        Assert.InRange(waveform.Peaks[10], 0.95f, 1.0f);
        Assert.InRange(waveform.Peaks[100], 0.45f, 0.55f);
        Assert.True(waveform.Rms[10] < waveform.Peaks[10]);
    }

    [Theory]
    [InlineData(90.0)]
    [InlineData(120.0)]
    [InlineData(128.0)]
    [InlineData(140.0)]
    public void BpmDetector_AccuratelyDetectsSyntheticDrumLoops(double expectedBpm)
    {
        var loop = SyntheticAudioBuilder.CreateDrumBeatLoop(expectedBpm, durationSeconds: 8.0, sampleRate: 44100);
        var detector = new BpmDetector();

        var estimate = detector.Detect(loop, sampleRate: 44100);

        Assert.NotNull(estimate);
        Assert.True(estimate!.IsLoop, $"Expected {expectedBpm} BPM loop to be classified as loop.");
        Assert.InRange(estimate.Bpm, expectedBpm - 2.0, expectedBpm + 2.0);
        Assert.True(estimate.Confidence > 0.3, $"Expected strong confidence, got {estimate.Confidence}.");
    }

    [Fact]
    public void BpmDetector_ReturnsNullForShortOneShot()
    {
        var oneShot = SyntheticAudioBuilder.CreateDrumBeatLoop(120.0, durationSeconds: 0.4, sampleRate: 44100);
        var detector = new BpmDetector();

        var estimate = detector.Detect(oneShot, sampleRate: 44100);

        Assert.Null(estimate);
    }

    [Theory]
    [InlineData(new[] { 60, 64, 67, 72 }, "C", "8B", MusicalScale.Major)]      // C Major (C4, E4, G4, C5)
    [InlineData(new[] { 57, 60, 64, 69 }, "Am", "8A", MusicalScale.Minor)]     // A Minor (A3, C4, E4, A4)
    [InlineData(new[] { 62, 66, 69, 74 }, "D", "10B", MusicalScale.Major)]     // D Major (D4, F#4, A4, D5)
    [InlineData(new[] { 54, 57, 61, 66 }, "F#m", "11A", MusicalScale.Minor)]   // F# Minor (F#3, A3, C#4, F#4)
    public void KeyDetector_IdentifiesMusicalKeyAndCamelotNotation(
        int[] chordMidiNotes,
        string expectedNotation,
        string expectedCamelot,
        MusicalScale expectedScale)
    {
        var audio = SyntheticAudioBuilder.CreateChordProgression(chordMidiNotes, durationSeconds: 3.0, sampleRate: 44100);
        var detector = new KeyDetector();

        var key = detector.Detect(audio, sampleRate: 44100);

        Assert.NotNull(key);
        Assert.Equal(expectedNotation, key!.Notation);
        Assert.Equal(expectedCamelot, key.CamelotCode);
        Assert.Equal(expectedScale, key.Scale);
        Assert.True(key.Confidence > 0.4);
    }

    [Fact]
    public async Task AudioAnalysisPipeline_RunsWaveformBpmAndKeyInParallel()
    {
        // Combine a 124 BPM rhythmic pulse with an A-minor harmonic pad
        var drums = SyntheticAudioBuilder.CreateDrumBeatLoop(124.0, durationSeconds: 6.0, sampleRate: 44100);
        var chord = SyntheticAudioBuilder.CreateChordProgression([57, 60, 64, 69], durationSeconds: 6.0, sampleRate: 44100);
        var mixed = new float[drums.Length];
        for (var i = 0; i < mixed.Length; i++)
        {
            mixed[i] = Math.Clamp(drums[i] * 0.65f + chord[i] * 0.35f, -1.0f, 1.0f);
        }

        var wavBytes = SyntheticAudioBuilder.CreateWav16BitPcm(mixed, sampleRate: 44100, channels: 1);
        var pipeline = new AudioAnalysisPipeline(
            new WaveAudioDecoder(),
            new WaveformGenerator(),
            new BpmDetector(),
            new KeyDetector(),
            Microsoft.Extensions.Options.Options.Create(new AudioProcessingOptions
            {
                WaveformBuckets = 256,
                AnalysisSampleRate = 44100
            }));

        await using var stream = new MemoryStream(wavBytes);
        var result = await pipeline.AnalyzeAsync(stream, ".wav");

        Assert.Equal(256, result.Waveform.BucketCount);
        Assert.NotNull(result.Bpm);
        Assert.InRange(result.Bpm!.Bpm, 121.0, 127.0);
        Assert.NotNull(result.Key);
        Assert.Equal("Am", result.Key!.Notation);
        Assert.Equal("8A", result.Key.CamelotCode);
    }
}
