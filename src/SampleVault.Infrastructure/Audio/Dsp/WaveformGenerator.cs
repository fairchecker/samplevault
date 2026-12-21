using SampleVault.Application.Abstractions;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Infrastructure.Audio.Dsp;

/// <summary>
/// Generates compact normalized peak and RMS amplitude envelopes for UI waveform rendering.
/// </summary>
public sealed class WaveformGenerator : IWaveformGenerator
{
    public WaveformData Generate(ReadOnlySpan<float> monoSamples, int sampleRate, int bucketCount)
    {
        var effectiveBuckets = Math.Clamp(bucketCount, 16, 4096);
        var durationSeconds = sampleRate > 0 ? (double)monoSamples.Length / sampleRate : 0.0;

        if (monoSamples.IsEmpty)
        {
            return new WaveformData(
                effectiveBuckets,
                new float[effectiveBuckets],
                new float[effectiveBuckets],
                durationSeconds);
        }

        var peaks = new float[effectiveBuckets];
        var rms = new float[effectiveBuckets];
        var samplesPerBucket = (double)monoSamples.Length / effectiveBuckets;

        var globalMaxPeak = 0.0f;

        for (var b = 0; b < effectiveBuckets; b++)
        {
            var start = (int)Math.Floor(b * samplesPerBucket);
            var end = (int)Math.Ceiling((b + 1) * samplesPerBucket);
            if (end <= start)
            {
                end = Math.Min(start + 1, monoSamples.Length);
            }
            else if (end > monoSamples.Length)
            {
                end = monoSamples.Length;
            }

            if (start >= monoSamples.Length)
            {
                break;
            }

            var maxAbs = 0.0f;
            var sumSq = 0.0;
            var count = end - start;

            for (var i = start; i < end; i++)
            {
                var v = monoSamples[i];
                var abs = MathF.Abs(v);
                if (abs > maxAbs)
                {
                    maxAbs = abs;
                }

                sumSq += v * (double)v;
            }

            peaks[b] = maxAbs;
            rms[b] = (float)Math.Sqrt(sumSq / count);
            if (maxAbs > globalMaxPeak)
            {
                globalMaxPeak = maxAbs;
            }
        }

        // Normalize amplitudes cleanly into [0, 1] when signal is non-silent
        if (globalMaxPeak > 1e-6f)
        {
            var scale = 1.0f / globalMaxPeak;
            for (var b = 0; b < effectiveBuckets; b++)
            {
                peaks[b] = MathF.Round(Math.Clamp(peaks[b] * scale, 0.0f, 1.0f), 4);
                rms[b] = MathF.Round(Math.Clamp(rms[b] * scale, 0.0f, 1.0f), 4);
            }
        }

        return new WaveformData(effectiveBuckets, peaks, rms, Math.Round(durationSeconds, 4));
    }
}
