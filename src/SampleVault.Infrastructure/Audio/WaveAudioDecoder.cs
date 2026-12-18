using System.Buffers.Binary;
using System.Text;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;

namespace SampleVault.Infrastructure.Audio;

/// <summary>
/// Zero-dependency pure C# RIFF/WAV decoder supporting 8/16/24/32-bit PCM, 32/64-bit IEEE Float,
/// and WAVE_FORMAT_EXTENSIBLE with automatic mono downmix and linear resampling.
/// </summary>
public sealed class WaveAudioDecoder : IAudioDecoder
{
    private const ushort FormatPcm = 1;
    private const ushort FormatIeeeFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    private static readonly Guid SubFormatPcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubFormatIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    public async Task<DecodedAudio> DecodeAsync(
        Stream audioStream,
        string extension,
        int targetSampleRate,
        CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await audioStream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        return DecodeBytes(bytes, targetSampleRate);
    }

    public DecodedAudio DecodeBytes(ReadOnlySpan<byte> data, int targetSampleRate)
    {
        if (data.Length < 44 ||
            !data[..4].SequenceEqual("RIFF"u8) ||
            !data.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("Input stream is not a valid RIFF/WAVE file.");
        }

        ushort audioFormat = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        bool fmtFound = false;

        int dataOffset = -1;
        int dataLength = 0;

        var offset = 12;
        while (offset + 8 <= data.Length)
        {
            var chunkId = Encoding.ASCII.GetString(data.Slice(offset, 4));
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 4, 4));
            var chunkDataOffset = offset + 8;

            if (chunkSize < 0 || chunkDataOffset + chunkSize > data.Length)
            {
                // Clamp truncated trailing data chunk gracefully
                chunkSize = Math.Max(0, data.Length - chunkDataOffset);
            }

            if (chunkId == "fmt " && chunkSize >= 16)
            {
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkDataOffset, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkDataOffset + 2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(chunkDataOffset + 4, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkDataOffset + 14, 2));

                if (audioFormat == FormatExtensible && chunkSize >= 40)
                {
                    var subFormatGuid = new Guid(data.Slice(chunkDataOffset + 24, 16));
                    if (subFormatGuid == SubFormatPcm)
                    {
                        audioFormat = FormatPcm;
                    }
                    else if (subFormatGuid == SubFormatIeeeFloat)
                    {
                        audioFormat = FormatIeeeFloat;
                    }
                }

                fmtFound = true;
            }
            else if (chunkId == "data")
            {
                dataOffset = chunkDataOffset;
                dataLength = chunkSize;
                if (fmtFound)
                {
                    break;
                }
            }

            offset = chunkDataOffset + chunkSize + (chunkSize & 1);
        }

        if (!fmtFound || dataOffset < 0 || channels == 0 || sampleRate <= 0)
        {
            throw new InvalidDataException("WAVE file is missing a valid fmt or data chunk.");
        }

        if (audioFormat != FormatPcm && audioFormat != FormatIeeeFloat)
        {
            throw new NotSupportedException($"Unsupported WAVE audio format tag: 0x{audioFormat:X4}.");
        }

        var bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0)
        {
            throw new InvalidDataException($"Invalid WAVE bit depth: {bitsPerSample}.");
        }

        var frameSize = bytesPerSample * channels;
        var frameCount = dataLength / frameSize;
        var mono = new float[frameCount];
        var pcmSpan = data.Slice(dataOffset, frameCount * frameSize);

        var invChannels = 1.0f / channels;
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sum = 0.0f;
            var frameStart = frame * frameSize;
            for (var ch = 0; ch < channels; ch++)
            {
                var sampleStart = frameStart + ch * bytesPerSample;
                sum += ReadSample(pcmSpan.Slice(sampleStart, bytesPerSample), audioFormat, bitsPerSample);
            }

            mono[frame] = sum * invChannels;
        }

        var durationSeconds = (double)frameCount / sampleRate;
        var codecName = audioFormat == FormatIeeeFloat
            ? $"pcm_f{bitsPerSample}le"
            : $"pcm_s{bitsPerSample}le";

        var metadata = new AudioMetadata(
            DurationSeconds: durationSeconds,
            SampleRate: sampleRate,
            Channels: channels,
            BitDepth: bitsPerSample,
            AudioCodec: codecName);

        var effectiveRate = targetSampleRate > 0 ? targetSampleRate : sampleRate;
        var resampled = effectiveRate == sampleRate
            ? mono
            : ResampleLinear(mono, sampleRate, effectiveRate);

        return new DecodedAudio(resampled, effectiveRate, metadata);
    }

    private static float ReadSample(ReadOnlySpan<byte> sampleBytes, ushort format, ushort bitsPerSample)
    {
        if (format == FormatIeeeFloat)
        {
            return bitsPerSample switch
            {
                32 => Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(sampleBytes), -1.0f, 1.0f),
                64 => (float)Math.Clamp(BinaryPrimitives.ReadDoubleLittleEndian(sampleBytes), -1.0, 1.0),
                _ => throw new NotSupportedException($"Unsupported IEEE float bit depth: {bitsPerSample}.")
            };
        }

        return bitsPerSample switch
        {
            8 => (sampleBytes[0] - 128) / 128.0f,
            16 => BinaryPrimitives.ReadInt16LittleEndian(sampleBytes) / 32768.0f,
            24 => ReadInt24LittleEndian(sampleBytes) / 8388608.0f,
            32 => BinaryPrimitives.ReadInt32LittleEndian(sampleBytes) / 2147483648.0f,
            _ => throw new NotSupportedException($"Unsupported PCM bit depth: {bitsPerSample}.")
        };
    }

    private static int ReadInt24LittleEndian(ReadOnlySpan<byte> bytes)
    {
        var value = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
        if ((value & 0x800000) != 0)
        {
            value |= unchecked((int)0xFF000000);
        }

        return value;
    }

    private static float[] ResampleLinear(float[] input, int sourceRate, int targetRate)
    {
        if (input.Length == 0)
        {
            return [];
        }

        var ratio = (double)sourceRate / targetRate;
        var outputLength = Math.Max(1, (int)Math.Round(input.Length / ratio));
        var output = new float[outputLength];

        for (var i = 0; i < outputLength; i++)
        {
            var srcPos = i * ratio;
            var idx0 = (int)srcPos;
            var frac = (float)(srcPos - idx0);
            var idx1 = Math.Min(idx0 + 1, input.Length - 1);
            output[i] = input[idx0] * (1.0f - frac) + input[idx1] * frac;
        }

        return output;
    }
}
