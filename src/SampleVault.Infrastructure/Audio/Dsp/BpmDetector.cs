using SampleVault.Application.Abstractions;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Infrastructure.Audio.Dsp;

/// <summary>
/// Musical tempo (BPM) estimator using STFT log-compressed spectral flux onset strength,
/// unbiased autocorrelation with harmonic comb reinforcement, tempo octave disambiguation,
/// and parabolic sub-frame peak refinement.
/// </summary>
public sealed class BpmDetector : IBpmDetector
{
    private const int WindowSize = 1024;
    private const int HopSize = 512;
    private const double MinBpm = 60.0;
    private const double MaxBpm = 200.0;
    private const double MinDurationSeconds = 1.2;
    private const double MaxAnalysisSeconds = 45.0;

    public BpmEstimate? Detect(ReadOnlySpan<float> monoSamples, int sampleRate)
    {
        if (sampleRate <= 0 || monoSamples.Length < WindowSize * 4)
        {
            return null;
        }

        var durationSeconds = (double)monoSamples.Length / sampleRate;
        if (durationSeconds < MinDurationSeconds)
        {
            // Short one-shots (kicks, snares, fx hits) do not have a meaningful loop tempo
            return null;
        }

        var maxSamples = Math.Min(monoSamples.Length, (int)(MaxAnalysisSeconds * sampleRate));
        var segment = monoSamples[..maxSamples];

        // Check signal energy to avoid returning noise tempo for silence
        var energy = 0.0;
        for (var i = 0; i < segment.Length; i += 8)
        {
            energy += segment[i] * (double)segment[i];
        }

        if (energy / (segment.Length / 8.0) < 1e-8)
        {
            return null;
        }

        var onsetEnvelope = ComputeSpectralFluxEnvelope(segment);
        if (onsetEnvelope.Length < 32)
        {
            return null;
        }

        var onsetRate = (double)sampleRate / HopSize;
        var minLag = Math.Max(4, (int)Math.Floor(60.0 * onsetRate / MaxBpm));
        var maxLag = Math.Min(onsetEnvelope.Length / 2 - 2, (int)Math.Ceiling(60.0 * onsetRate / MinBpm));

        if (maxLag <= minLag + 2)
        {
            return null;
        }

        var maxAcLag = Math.Min(onsetEnvelope.Length - 2, maxLag * 3 + 2);
        var ac = ComputeNormalizedAutocorrelation(onsetEnvelope, maxAcLag);

        var scores = new double[maxLag + 1];
        var bestLag = minLag;
        var bestScore = double.NegativeInfinity;
        var scoreSum = 0.0;
        var scoreCount = 0;

        for (var lag = minLag; lag <= maxLag; lag++)
        {
            // Harmonic comb reinforcement at 1x, 2x, 3x beat periods
            var comb = 0.55 * ac[lag];
            var weightSum = 0.55;

            if (lag * 2 < ac.Length)
            {
                comb += 0.30 * ac[lag * 2];
                weightSum += 0.30;
            }

            if (lag * 3 < ac.Length)
            {
                comb += 0.15 * ac[lag * 3];
                weightSum += 0.15;
            }

            comb /= weightSum;

            var candidateBpm = 60.0 * onsetRate / lag;

            // Gentle log-normal perceptual tempo prior centered at 120 BPM
            var logDist = Math.Log2(candidateBpm / 120.0);
            var prior = Math.Exp(-0.5 * (logDist * logDist) / (0.65 * 0.65));

            var combinedScore = comb * (0.75 + 0.25 * prior);

            // Octave disambiguation: if half-lag (2x BPM) is within [MinBpm, 185] and has nearly identical
            // autocorrelation strength, this lag is likely a half-time alias (e.g., 64 BPM for a 128 BPM loop)
            var halfLag = lag / 2;
            if (halfLag >= minLag && candidateBpm * 2.0 <= 185.0 && ac[lag] > 0)
            {
                var halfPeak = Math.Max(ac[halfLag], Math.Max(ac[Math.Max(1, halfLag - 1)], ac[Math.Min(ac.Length - 1, halfLag + 1)]));
                if (halfPeak >= 0.85 * ac[lag])
                {
                    combinedScore *= 0.65;
                }
            }

            scores[lag] = combinedScore;
            scoreSum += Math.Max(0.0, combinedScore);
            scoreCount++;

            if (combinedScore > bestScore)
            {
                bestScore = combinedScore;
                bestLag = lag;
            }
        }

        if (bestScore <= 0.02)
        {
            return null;
        }

        // Post-selection octave check: if bestLag is a half-time alias (< 95 BPM) and halfLag
        // (2x BPM, <= 185 BPM) exhibits strong autocorrelation, promote to the true beat period.
        var initialBpm = 60.0 * onsetRate / bestLag;
        if (initialBpm < 95.0 && initialBpm * 2.0 <= 185.0)
        {
            var halfLag = bestLag / 2;
            if (halfLag >= minLag)
            {
                var bestHalfLag = halfLag;
                var bestHalfAc = ac[halfLag];
                for (var cand = Math.Max(minLag, halfLag - 1); cand <= Math.Min(maxLag, halfLag + 1); cand++)
                {
                    if (ac[cand] > bestHalfAc)
                    {
                        bestHalfAc = ac[cand];
                        bestHalfLag = cand;
                    }
                }

                if (bestHalfAc >= 0.70 * ac[bestLag])
                {
                    bestLag = bestHalfLag;
                    bestScore = scores[bestHalfLag];
                }
            }
        }

        // Parabolic interpolation on raw autocorrelation around bestLag for sub-frame precision
        var refinedLag = (double)bestLag;
        if (bestLag > minLag && bestLag < maxLag)
        {
            var yPrev = ac[bestLag - 1];
            var yCurr = ac[bestLag];
            var yNext = ac[bestLag + 1];
            var denom = yPrev - 2.0 * yCurr + yNext;
            if (Math.Abs(denom) > 1e-12 && yCurr >= yPrev && yCurr >= yNext)
            {
                var shift = 0.5 * (yPrev - yNext) / denom;
                refinedLag = bestLag + Math.Clamp(shift, -0.5, 0.5);
            }
        }

        var bpm = Math.Clamp(60.0 * onsetRate / refinedLag, MinBpm, MaxBpm);
        var meanScore = scoreCount > 0 ? scoreSum / scoreCount : 0.0;
        var prominence = meanScore > 1e-9 ? Math.Clamp((bestScore - meanScore) / (bestScore + meanScore), 0.0, 1.0) : 0.0;
        var confidence = Math.Clamp(0.5 * ac[bestLag] + 0.5 * prominence, 0.0, 1.0);
        var isLoop = durationSeconds >= 1.5 && confidence >= 0.20;

        return new BpmEstimate(Math.Round(bpm, 2), Math.Round(confidence, 4), isLoop);
    }

    private static double[] ComputeSpectralFluxEnvelope(ReadOnlySpan<float> samples)
    {
        var frameCount = Math.Max(0, (samples.Length - WindowSize) / HopSize + 1);
        var flux = new double[frameCount];

        var window = FastFourierTransform.CreateHannWindow(WindowSize);
        var real = new double[WindowSize];
        var imag = new double[WindowSize];
        var halfBins = WindowSize / 2;
        var prevLogMag = new double[halfBins];

        for (var frame = 0; frame < frameCount; frame++)
        {
            var offset = frame * HopSize;
            for (var i = 0; i < WindowSize; i++)
            {
                real[i] = samples[offset + i] * window[i];
                imag[i] = 0.0;
            }

            FastFourierTransform.Forward(real, imag);

            var frameFlux = 0.0;
            for (var bin = 1; bin < halfBins; bin++)
            {
                var mag = Math.Sqrt(real[bin] * real[bin] + imag[bin] * imag[bin]);
                var logMag = Math.Log(1.0 + 10.0 * mag);
                var diff = logMag - prevLogMag[bin];
                if (diff > 0.0)
                {
                    frameFlux += diff;
                }

                prevLogMag[bin] = logMag;
            }

            flux[frame] = frameFlux;
        }

        // Subtract adaptive local mean (median-like baseline removal) and half-wave rectify
        const int smoothRadius = 6;
        var normalized = new double[frameCount];
        var maxVal = 0.0;

        for (var i = 0; i < frameCount; i++)
        {
            var start = Math.Max(0, i - smoothRadius);
            var end = Math.Min(frameCount - 1, i + smoothRadius);
            var localSum = 0.0;
            for (var j = start; j <= end; j++)
            {
                localSum += flux[j];
            }

            var localMean = localSum / (end - start + 1);
            var val = Math.Max(0.0, flux[i] - localMean * 1.05);
            normalized[i] = val;
            if (val > maxVal)
            {
                maxVal = val;
            }
        }

        // Apply gentle 3-tap smoothing so sub-frame onset periods align cleanly in autocorrelation
        var smoothed = new double[frameCount];
        var smoothedMax = 0.0;

        for (var i = 0; i < frameCount; i++)
        {
            var prev = i > 0 ? normalized[i - 1] : 0.0;
            var next = i + 1 < frameCount ? normalized[i + 1] : 0.0;
            var s = 0.25 * prev + 0.50 * normalized[i] + 0.25 * next;
            smoothed[i] = s;
            if (s > smoothedMax)
            {
                smoothedMax = s;
            }
        }

        if (smoothedMax > 1e-9)
        {
            for (var i = 0; i < frameCount; i++)
            {
                smoothed[i] /= smoothedMax;
            }
        }

        return smoothed;
    }

    private static double[] ComputeNormalizedAutocorrelation(double[] envelope, int maxLag)
    {
        var n = envelope.Length;
        var ac = new double[maxLag + 1];

        var zeroLag = 0.0;
        for (var i = 0; i < n; i++)
        {
            zeroLag += envelope[i] * envelope[i];
        }

        if (zeroLag < 1e-12)
        {
            return ac;
        }

        var meanZero = zeroLag / n;
        ac[0] = 1.0;

        for (var lag = 1; lag <= maxLag; lag++)
        {
            var count = n - lag;
            if (count <= 0)
            {
                break;
            }

            var sum = 0.0;
            for (var i = 0; i < count; i++)
            {
                sum += envelope[i] * envelope[i + lag];
            }

            ac[lag] = Math.Clamp((sum / count) / meanZero, 0.0, 1.0);
        }

        return ac;
    }
}
