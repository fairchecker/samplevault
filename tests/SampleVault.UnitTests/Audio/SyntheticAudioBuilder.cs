using System.Buffers.Binary;

namespace SampleVault.UnitTests.Audio;

internal static class SyntheticAudioBuilder
{
    public static byte[] CreateWav16BitPcm(float[] samples, int sampleRate = 44100, short channels = 1)
    {
        var dataSize = samples.Length * 2;
        var bytes = new byte[44 + dataSize];
        var span = bytes.AsSpan();

        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), 36 + dataSize);
        "WAVE"u8.CopyTo(span.Slice(8, 4));
        "fmt "u8.CopyTo(span.Slice(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(20, 2), 1); // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(22, 2), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), sampleRate * channels * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(32, 2), (ushort)(channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34, 2), 16);
        "data"u8.CopyTo(span.Slice(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), dataSize);

        for (var i = 0; i < samples.Length; i++)
        {
            var clamped = Math.Clamp(samples[i], -1.0f, 1.0f);
            var pcm16 = (short)Math.Round(clamped * 32767.0f);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(44 + i * 2, 2), pcm16);
        }

        return bytes;
    }

    public static byte[] CreateWav32BitFloat(float[] samples, int sampleRate = 44100, short channels = 1)
    {
        var dataSize = samples.Length * 4;
        var bytes = new byte[44 + dataSize];
        var span = bytes.AsSpan();

        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), 36 + dataSize);
        "WAVE"u8.CopyTo(span.Slice(8, 4));
        "fmt "u8.CopyTo(span.Slice(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(20, 2), 3); // IEEE Float
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(22, 2), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), sampleRate * channels * 4);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(32, 2), (ushort)(channels * 4));
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34, 2), 32);
        "data"u8.CopyTo(span.Slice(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), dataSize);

        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(span.Slice(44 + i * 4, 4), samples[i]);
        }

        return bytes;
    }

    public static float[] CreateDrumBeatLoop(double bpm, double durationSeconds = 8.0, int sampleRate = 44100)
    {
        var totalSamples = (int)(durationSeconds * sampleRate);
        var samples = new float[totalSamples];
        var beatPeriodSamples = sampleRate * 60.0 / bpm;
        var rng = new Random(42);

        for (var beatIndex = 0; ; beatIndex++)
        {
            var start = (int)Math.Round(beatIndex * beatPeriodSamples);
            if (start >= totalSamples)
            {
                break;
            }

            // Synthesize punchy broadband transient (kick pitch-drop + click noise burst)
            var hitLength = Math.Min((int)(0.12 * sampleRate), totalSamples - start);
            for (var i = 0; i < hitLength; i++)
            {
                var t = (double)i / sampleRate;
                var env = Math.Exp(-t * 32.0);
                var freq = 55.0 + 180.0 * Math.Exp(-t * 45.0);
                var tone = Math.Sin(2.0 * Math.PI * freq * t);
                var click = i < 400 ? (rng.NextDouble() * 2.0 - 1.0) * Math.Exp(-t * 160.0) : 0.0;
                samples[start + i] = Math.Clamp(samples[start + i] + (float)((tone * 0.7 + click * 0.5) * env), -1.0f, 1.0f);
            }
        }

        return samples;
    }

    public static float[] CreateChordProgression(int[] midiNotes, double durationSeconds = 3.0, int sampleRate = 44100)
    {
        var totalSamples = (int)(durationSeconds * sampleRate);
        var samples = new float[totalSamples];
        var freqs = midiNotes.Select(n => 440.0 * Math.Pow(2.0, (n - 69) / 12.0)).ToArray();

        for (var i = 0; i < totalSamples; i++)
        {
            var t = (double)i / sampleRate;
            var sum = 0.0;
            foreach (var f in freqs)
            {
                // Fundamental + subtle 2nd harmonic
                sum += Math.Sin(2.0 * Math.PI * f * t) * 0.8 + Math.Sin(2.0 * Math.PI * 2.0 * f * t) * 0.2;
            }

            samples[i] = (float)(sum / freqs.Length * 0.7);
        }

        return samples;
    }
}
