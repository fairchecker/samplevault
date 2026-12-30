using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;

namespace SampleVault.Infrastructure.Audio;

/// <summary>
/// Universal audio decoder powered by FFmpeg/FFprobe.
/// Decodes MP3, FLAC, OGG, AIFF, M4A, OPUS, WMA, WAV, and any FFmpeg-supported codec
/// into mono 32-bit float PCM for downstream DSP analysis.
/// </summary>
public sealed class FfmpegAudioDecoder(
    IOptions<AudioProcessingOptions> options,
    ILogger<FfmpegAudioDecoder> logger) : IAudioDecoder
{
    public async Task<DecodedAudio> DecodeAsync(
        Stream audioStream,
        string extension,
        int targetSampleRate,
        CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var effectiveRate = targetSampleRate > 0 ? targetSampleRate : opts.AnalysisSampleRate;
        var normalizedExt = string.IsNullOrWhiteSpace(extension) ? ".bin" : (extension.StartsWith('.') ? extension : "." + extension);

        var tempFile = Path.Combine(Path.GetTempPath(), $"samplevault_{Guid.NewGuid():N}{normalizedExt}");

        try
        {
            await using (var fs = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 64 * 1024, useAsync: true))
            {
                await audioStream.CopyToAsync(fs, cancellationToken);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, opts.DecodeTimeoutSeconds)));

            var probeTask = ProbeMetadataAsync(tempFile, opts.FfprobePath, timeoutCts.Token);
            var pcmTask = DecodeToMonoFloatPcmAsync(tempFile, opts.FfmpegPath, effectiveRate, timeoutCts.Token);

            await Task.WhenAll(probeTask, pcmTask);

            var monoSamples = pcmTask.Result;
            var probed = probeTask.Result;
            var decodedDuration = (double)monoSamples.Length / effectiveRate;

            var metadata = probed is not null
                ? probed with
                {
                    DurationSeconds = probed.DurationSeconds > 0 ? probed.DurationSeconds : decodedDuration
                }
                : new AudioMetadata(
                    DurationSeconds: decodedDuration,
                    SampleRate: effectiveRate,
                    Channels: 1,
                    BitDepth: null,
                    AudioCodec: normalizedExt.TrimStart('.'));

            return new DecodedAudio(monoSamples, effectiveRate, metadata);
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Failed to delete temporary decode file {TempFile}", tempFile);
            }
        }
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = options.Value.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");

            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cts.Token);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private async Task<AudioMetadata?> ProbeMetadataAsync(
        string filePath,
        string ffprobePath,
        CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("quiet");
            psi.ArgumentList.Add("-print_format");
            psi.ArgumentList.Add("json");
            psi.ArgumentList.Add("-show_format");
            psi.ArgumentList.Add("-show_streams");
            psi.ArgumentList.Add("-select_streams");
            psi.ArgumentList.Add("a:0");
            psi.ArgumentList.Add(filePath);

            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            var json = await stdoutTask;
            _ = await stderrTask;

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            double duration = 0;
            int sampleRate = 0;
            int channels = 0;
            int? bitDepth = null;
            string? codec = null;

            if (doc.RootElement.TryGetProperty("streams", out var streams) &&
                streams.ValueKind == JsonValueKind.Array &&
                streams.GetArrayLength() > 0)
            {
                var stream = streams[0];
                if (stream.TryGetProperty("sample_rate", out var srProp) &&
                    int.TryParse(srProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sr))
                {
                    sampleRate = sr;
                }

                if (stream.TryGetProperty("channels", out var chProp) && chProp.TryGetInt32(out var ch))
                {
                    channels = ch;
                }

                if (stream.TryGetProperty("bits_per_raw_sample", out var bprs) &&
                    int.TryParse(bprs.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawBits) &&
                    rawBits > 0)
                {
                    bitDepth = rawBits;
                }
                else if (stream.TryGetProperty("bits_per_sample", out var bps) &&
                         bps.TryGetInt32(out var bits) &&
                         bits > 0)
                {
                    bitDepth = bits;
                }

                if (stream.TryGetProperty("codec_name", out var codecProp))
                {
                    codec = codecProp.GetString();
                }

                if (stream.TryGetProperty("duration", out var durProp) &&
                    double.TryParse(durProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sDur))
                {
                    duration = sDur;
                }
            }

            if (duration <= 0 &&
                doc.RootElement.TryGetProperty("format", out var format) &&
                format.TryGetProperty("duration", out var fDurProp) &&
                double.TryParse(fDurProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fDur))
            {
                duration = fDur;
            }

            if (sampleRate <= 0)
            {
                return null;
            }

            return new AudioMetadata(duration, sampleRate, Math.Max(1, channels), bitDepth, codec);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "ffprobe metadata extraction skipped/failed for {FilePath}", filePath);
            return null;
        }
    }

    private static async Task<float[]> DecodeToMonoFloatPcmAsync(
        string filePath,
        string ffmpegPath,
        int targetSampleRate,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add(targetSampleRate.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("f32le");
        psi.ArgumentList.Add("pipe:1");

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start FFmpeg process at '{ffmpegPath}'.");

        using var pcmBuffer = new MemoryStream();
        var copyTask = process.StandardOutput.BaseStream.CopyToAsync(pcmBuffer, cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await Task.WhenAll(copyTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            var stderr = await stderrTask;
            throw new InvalidOperationException(
                $"FFmpeg failed with exit code {process.ExitCode}: {stderr.Trim()}");
        }

        var rawBytes = pcmBuffer.GetBuffer();
        var byteLength = (int)pcmBuffer.Length;
        var sampleCount = byteLength / sizeof(float);
        var samples = new float[sampleCount];

        if (sampleCount > 0)
        {
            MemoryMarshal.Cast<byte, float>(rawBytes.AsSpan(0, sampleCount * sizeof(float))).CopyTo(samples);
        }

        return samples;
    }
}
