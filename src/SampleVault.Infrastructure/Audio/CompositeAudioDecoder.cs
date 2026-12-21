using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;

namespace SampleVault.Infrastructure.Audio;

/// <summary>
/// Routes standard PCM/Float WAV files through the zero-overhead pure-C# decoder when enabled,
/// and delegates all other formats (MP3, FLAC, OGG, AIFF, M4A, OPUS, compressed WAV) to FFmpeg.
/// </summary>
public sealed class CompositeAudioDecoder(
    WaveAudioDecoder waveDecoder,
    FfmpegAudioDecoder ffmpegDecoder,
    IOptions<AudioProcessingOptions> options,
    ILogger<CompositeAudioDecoder> logger) : IAudioDecoder
{
    public async Task<DecodedAudio> DecodeAsync(
        Stream audioStream,
        string extension,
        int targetSampleRate,
        CancellationToken cancellationToken = default)
    {
        var isWav = string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".wave", StringComparison.OrdinalIgnoreCase);

        if (isWav && options.Value.PreferBuiltInWavDecoder)
        {
            using var buffered = new MemoryStream();
            await audioStream.CopyToAsync(buffered, cancellationToken);
            var bytes = buffered.ToArray();

            try
            {
                return waveDecoder.DecodeBytes(bytes, targetSampleRate);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
            {
                logger.LogDebug(
                    ex,
                    "Built-in WAV decoder could not decode variant; falling back to FFmpeg.");

                buffered.Position = 0;
                return await ffmpegDecoder.DecodeAsync(buffered, extension, targetSampleRate, cancellationToken);
            }
        }

        return await ffmpegDecoder.DecodeAsync(audioStream, extension, targetSampleRate, cancellationToken);
    }
}
