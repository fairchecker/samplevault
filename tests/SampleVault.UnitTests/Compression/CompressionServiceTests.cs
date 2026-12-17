using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using NSubstitute;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Enums;
using SampleVault.Infrastructure.Compression;

namespace SampleVault.UnitTests.Compression;

public sealed class CompressionServiceTests
{
    private static CompressionService CreateService(CompressionAlgorithm defaultAlgorithm = CompressionAlgorithm.Lz4)
    {
        var options = new CompressionOptions
        {
            DefaultAlgorithm = defaultAlgorithm,
            Lz4FastMode = true,
            ZstdLevel = 3
        };

        var staticOptions = Microsoft.Extensions.Options.Options.Create(options);
        var monitor = Substitute.For<IOptionsMonitor<CompressionOptions>>();
        monitor.CurrentValue.Returns(options);

        ISampleCompressor[] compressors =
        [
            new Lz4SampleCompressor(staticOptions),
            new ZstdSampleCompressor(staticOptions),
            new NoOpSampleCompressor()
        ];

        return new CompressionService(compressors, monitor);
    }

    private static byte[] CreateSyntheticPcmAudioBytes(int sampleCount = 44_100 * 2)
    {
        // Repeating 16-bit PCM musical loop with decay and silence tail (realistic WAV sample)
        const int beatSamples = 11_025;
        var bytes = new byte[sampleCount * 2];
        for (var i = 0; i < sampleCount; i++)
        {
            var local = i % beatSamples;
            short pcm16;
            if (local < 5_000)
            {
                var t = local / 44_100.0;
                var envelope = Math.Exp(-t * 12.0);
                var sample = Math.Sin(2.0 * Math.PI * 220.0 * t) * 0.6 * envelope
                             + Math.Sin(2.0 * Math.PI * 440.0 * t) * 0.25 * envelope;
                pcm16 = (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);
            }
            else
            {
                pcm16 = 0;
            }

            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), pcm16);
        }

        return bytes;
    }

    [Theory]
    [InlineData(CompressionAlgorithm.Lz4)]
    [InlineData(CompressionAlgorithm.Zstd)]
    [InlineData(CompressionAlgorithm.None)]
    public void CompressAndDecompress_RoundTrip_MatchesByteForByte(CompressionAlgorithm algorithm)
    {
        var service = CreateService(algorithm);
        var original = CreateSyntheticPcmAudioBytes(22_050);

        var compressed = service.Compress(original, algorithm);
        var restored = service.Decompress(compressed, algorithm);

        Assert.Equal(original, restored);
        if (algorithm != CompressionAlgorithm.None)
        {
            Assert.True(compressed.Length < original.Length, $"{algorithm} should compress smooth PCM audio.");
        }
    }

    [Theory]
    [InlineData(CompressionAlgorithm.Lz4)]
    [InlineData(CompressionAlgorithm.Zstd)]
    [InlineData(CompressionAlgorithm.None)]
    public async Task StreamingCompressAndDecompress_RoundTrip_MatchesByteForByte(CompressionAlgorithm algorithm)
    {
        var service = CreateService(algorithm);
        var original = CreateSyntheticPcmAudioBytes(44_100);

        await using var sourceStream = new MemoryStream(original);
        await using var compressedStream = new MemoryStream();
        await service.CompressAsync(sourceStream, compressedStream, algorithm);

        compressedStream.Position = 0;
        await using var decompressionStream = service.CreateDecompressionStream(compressedStream, algorithm, leaveOpen: true);
        await using var restoredStream = new MemoryStream();
        await decompressionStream.CopyToAsync(restoredStream);

        Assert.Equal(original, restoredStream.ToArray());
    }

    [Fact]
    public void MixedCodecBackwardsCompatibility_CanDecompressOldLz4AfterSwitchingDefaultToZstd()
    {
        var lz4Service = CreateService(CompressionAlgorithm.Lz4);
        var zstdService = CreateService(CompressionAlgorithm.Zstd);
        var original = CreateSyntheticPcmAudioBytes(16_000);

        var lz4Payload = lz4Service.Compress(original); // stored under old default (LZ4)
        var zstdPayload = zstdService.Compress(original); // stored under new default (Zstd)

        // Zstd-configured service still seamlessly decompresses legacy LZ4 blobs
        Assert.Equal(original, zstdService.Decompress(lz4Payload, CompressionAlgorithm.Lz4));
        Assert.Equal(original, zstdService.Decompress(zstdPayload, CompressionAlgorithm.Zstd));
    }

    [Fact]
    public void Lz4Decompression_IsUltraFastOnMultiMegabyteSample()
    {
        var service = CreateService(CompressionAlgorithm.Lz4);
        var original = CreateSyntheticPcmAudioBytes(44_100 * 10); // ~882 KB PCM
        var compressed = service.Compress(original, CompressionAlgorithm.Lz4);

        // Warmup JIT
        _ = service.Decompress(compressed, CompressionAlgorithm.Lz4);

        var sw = Stopwatch.StartNew();
        var decompressed = service.Decompress(compressed, CompressionAlgorithm.Lz4);
        sw.Stop();

        Assert.Equal(original.Length, decompressed.Length);
        Assert.True(sw.ElapsedMilliseconds < 250, $"LZ4 decompression took unexpectedly long: {sw.ElapsedMilliseconds} ms");
    }
}
