using SampleVault.Application.Abstractions;
using SampleVault.Domain.Enums;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Infrastructure.Audio.Dsp;

/// <summary>
/// Musical key and Camelot notation estimator based on STFT log-frequency chromagram extraction
/// and Pearson correlation against Krumhansl-Schmuckler major/minor key profiles.
/// </summary>
public sealed class KeyDetector : IKeyDetector
{
    private const int WindowSize = 8192;
    private const int HopSize = 4096;
    private const double MinFrequencyHz = 80.0;
    private const double MaxFrequencyHz = 3600.0;
    private const double MaxAnalysisSeconds = 45.0;

    // Krumhansl-Kessler tonal hierarchy profiles (indexed 0 = Tonic .. 11 = Major 7th)
    private static readonly double[] MajorProfile =
    [
        6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88
    ];

    private static readonly double[] MinorProfile =
    [
        6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17
    ];

    public MusicalKey? Detect(ReadOnlySpan<float> monoSamples, int sampleRate)
    {
        if (sampleRate <= 0 || monoSamples.Length < 1024)
        {
            return null;
        }

        var maxSamples = Math.Min(monoSamples.Length, (int)(MaxAnalysisSeconds * sampleRate));
        var segment = monoSamples[..maxSamples];

        var chroma = ExtractChromagram(segment, sampleRate);
        var totalEnergy = chroma.Sum();
        if (totalEnergy < 1e-8)
        {
            return null;
        }

        // Normalize chroma vector
        for (var i = 0; i < 12; i++)
        {
            chroma[i] /= totalEnergy;
        }

        var bestPitchClass = 0;
        var bestScale = MusicalScale.Major;
        var bestCorrelation = double.NegativeInfinity;
        var secondBestCorrelation = double.NegativeInfinity;

        for (var tonic = 0; tonic < 12; tonic++)
        {
            var majCorr = PearsonCorrelationRotated(chroma, MajorProfile, tonic);
            UpdateBest(tonic, MusicalScale.Major, majCorr, ref bestPitchClass, ref bestScale, ref bestCorrelation, ref secondBestCorrelation);

            var minCorr = PearsonCorrelationRotated(chroma, MinorProfile, tonic);
            UpdateBest(tonic, MusicalScale.Minor, minCorr, ref bestPitchClass, ref bestScale, ref bestCorrelation, ref secondBestCorrelation);
        }

        if (bestCorrelation <= 0.15)
        {
            return null;
        }

        var margin = Math.Max(0.0, bestCorrelation - Math.Max(0.0, secondBestCorrelation));
        var confidence = Math.Clamp(0.65 * bestCorrelation + 0.35 * Math.Min(1.0, margin * 3.5), 0.0, 1.0);

        return MusicalKey.FromPitchClass(bestPitchClass, bestScale, confidence);
    }

    private static double[] ExtractChromagram(ReadOnlySpan<float> samples, int sampleRate)
    {
        var chroma = new double[12];
        var window = FastFourierTransform.CreateHannWindow(WindowSize);
        var real = new double[WindowSize];
        var imag = new double[WindowSize];

        var minBin = Math.Max(1, (int)Math.Floor(MinFrequencyHz * WindowSize / sampleRate));
        var maxBin = Math.Min(WindowSize / 2 - 1, (int)Math.Ceiling(MaxFrequencyHz * WindowSize / sampleRate));

        // Precompute pitch-class bin weights
        var binPitchClass = new int[maxBin + 1];
        var binWeight = new double[maxBin + 1];
        for (var bin = minBin; bin <= maxBin; bin++)
        {
            var freq = (double)bin * sampleRate / WindowSize;
            var midi = 69.0 + 12.0 * Math.Log2(freq / 440.0);
            var nearest = (int)Math.Round(midi);
            var distance = Math.Abs(midi - nearest);

            binPitchClass[bin] = ((nearest % 12) + 12) % 12;
            binWeight[bin] = Math.Max(0.0, 1.0 - 2.0 * distance);
        }

        // Handle short samples (< WindowSize) via zero-padded single FFT frame
        var frameCount = samples.Length <= WindowSize
            ? 1
            : (samples.Length - WindowSize) / HopSize + 1;

        for (var frame = 0; frame < frameCount; frame++)
        {
            var offset = frame * HopSize;
            var copyLen = Math.Min(WindowSize, samples.Length - offset);
            var frameEnergy = 0.0;

            for (var i = 0; i < copyLen; i++)
            {
                var s = samples[offset + i];
                frameEnergy += s * (double)s;
                real[i] = s * window[i];
                imag[i] = 0.0;
            }

            for (var i = copyLen; i < WindowSize; i++)
            {
                real[i] = 0.0;
                imag[i] = 0.0;
            }

            // Skip silent frames
            if (frameEnergy / Math.Max(1, copyLen) < 1e-8)
            {
                continue;
            }

            FastFourierTransform.Forward(real, imag);

            for (var bin = minBin; bin <= maxBin; bin++)
            {
                var weight = binWeight[bin];
                if (weight <= 0.0)
                {
                    continue;
                }

                var magnitude = Math.Sqrt(real[bin] * real[bin] + imag[bin] * imag[bin]);
                chroma[binPitchClass[bin]] += magnitude * weight;
            }
        }

        return chroma;
    }

    private static double PearsonCorrelationRotated(double[] chroma, double[] profile, int tonicOffset)
    {
        var meanX = 0.0;
        var meanY = 0.0;
        for (var i = 0; i < 12; i++)
        {
            meanX += chroma[(i + tonicOffset) % 12];
            meanY += profile[i];
        }

        meanX /= 12.0;
        meanY /= 12.0;

        var cov = 0.0;
        var varX = 0.0;
        var varY = 0.0;

        for (var i = 0; i < 12; i++)
        {
            var dx = chroma[(i + tonicOffset) % 12] - meanX;
            var dy = profile[i] - meanY;
            cov += dx * dy;
            varX += dx * dx;
            varY += dy * dy;
        }

        var denom = Math.Sqrt(varX * varY);
        return denom > 1e-12 ? cov / denom : 0.0;
    }

    private static void UpdateBest(
        int tonic,
        MusicalScale scale,
        double correlation,
        ref int bestPitchClass,
        ref MusicalScale bestScale,
        ref double bestCorrelation,
        ref double secondBestCorrelation)
    {
        if (correlation > bestCorrelation)
        {
            secondBestCorrelation = bestCorrelation;
            bestCorrelation = correlation;
            bestPitchClass = tonic;
            bestScale = scale;
        }
        else if (correlation > secondBestCorrelation)
        {
            secondBestCorrelation = correlation;
        }
    }
}
