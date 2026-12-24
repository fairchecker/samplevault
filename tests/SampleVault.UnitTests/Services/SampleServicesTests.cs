using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;
using SampleVault.Application.Services;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;
using SampleVault.Infrastructure.Compression;
using SampleVault.Infrastructure.Workers;
using SampleVault.UnitTests.Audio;

namespace SampleVault.UnitTests.Services;

public sealed class SampleServicesTests
{
    private static CompressionService CreateCompressionService(CompressionAlgorithm codec = CompressionAlgorithm.Lz4)
    {
        var opts = new CompressionOptions { DefaultAlgorithm = codec };
        var monitor = Substitute.For<IOptionsMonitor<CompressionOptions>>();
        monitor.CurrentValue.Returns(opts);
        var wrapped = Microsoft.Extensions.Options.Options.Create(opts);
        return new CompressionService(
            [new Lz4SampleCompressor(wrapped), new ZstdSampleCompressor(wrapped), new NoOpSampleCompressor()],
            monitor);
    }

    [Fact]
    public async Task SampleIngestionService_CompressesStoresAndDeduplicatesBySha256()
    {
        var storedSamples = new Dictionary<string, Sample>();
        SampleBlob? savedBlob = null;

        var repo = Substitute.For<ISampleRepository>();
        repo.GetBySha256Async(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => storedSamples.TryGetValue(ci.Arg<string>(), out var s) ? s : null);

        repo.AddSampleWithBlobAndJobAsync(
                Arg.Any<Sample>(),
                Arg.Any<SampleBlob>(),
                Arg.Any<SampleProcessingJob>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var sample = ci.Arg<Sample>();
                savedBlob = ci.Arg<SampleBlob>();
                storedSamples[sample.Sha256Hash] = sample;
                return Task.CompletedTask;
            });

        var queue = Substitute.For<IProcessingQueue>();
        var compression = CreateCompressionService(CompressionAlgorithm.Lz4);
        var service = new SampleIngestionService(
            repo,
            compression,
            queue,
            Microsoft.Extensions.Options.Options.Create(new AudioProcessingOptions()),
            NullLogger<SampleIngestionService>.Instance);

        var wavBytes = SyntheticAudioBuilder.CreateWav16BitPcm(new float[4410], 44100, 1);

        // First upload -> stored & queued
        await using var stream1 = new MemoryStream(wavBytes);
        var first = await service.IngestAsync(new SampleIngestionRequest(
            stream1,
            "Kick_128_Am.wav",
            Tags: ["Drums", "  kick ", "drums"]));

        Assert.False(first.IsDuplicate);
        Assert.Equal("Kick_128_Am", first.Sample.Name);
        Assert.Equal(".wav", first.Sample.Extension);
        Assert.Equal("audio/wav", first.Sample.ContentType);
        Assert.Equal(CompressionAlgorithm.Lz4, first.Sample.CompressionAlgorithm);
        Assert.Equal(["drums", "kick"], first.Sample.Tags);
        Assert.NotNull(savedBlob);
        Assert.Equal(wavBytes, compression.Decompress(savedBlob!.CompressedData, CompressionAlgorithm.Lz4));
        queue.Received(1).NotifyNewWork(first.Sample.Id);

        // Second upload with identical bytes -> deduplicated
        await using var stream2 = new MemoryStream(wavBytes);
        var second = await service.IngestAsync(new SampleIngestionRequest(stream2, "Kick_Copy.wav"));

        Assert.True(second.IsDuplicate);
        Assert.Equal(first.Sample.Id, second.Sample.Id);
        queue.Received(1).NotifyNewWork(Arg.Any<Guid>());
    }

    [Fact]
    public async Task SampleDownloadService_StreamsByteRangeAndBatchZipCorrectly()
    {
        var compression = CreateCompressionService(CompressionAlgorithm.Zstd);
        var payload1 = SyntheticAudioBuilder.CreateWav16BitPcm([0.1f, 0.2f, -0.3f, 0.4f, 0.5f, -0.6f], 44100, 1);
        var payload2 = SyntheticAudioBuilder.CreateWav16BitPcm([-0.5f, 0.5f, -0.25f, 0.25f], 44100, 1);

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var compressed1 = compression.Compress(payload1, CompressionAlgorithm.Zstd);
        var compressed2 = compression.Compress(payload2, CompressionAlgorithm.Zstd);

        var desc1 = new SampleDownloadDescriptor(id1, "snare.wav", "audio/wav", "hash1", payload1.Length, compressed1.Length, CompressionAlgorithm.Zstd, DateTimeOffset.UtcNow);
        var desc2 = new SampleDownloadDescriptor(id2, "snare.wav", "audio/wav", "hash2", payload2.Length, compressed2.Length, CompressionAlgorithm.Zstd, DateTimeOffset.UtcNow);

        var repo = Substitute.For<ISampleRepository>();
        repo.OpenCompressedBlobStreamAsync(id1, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<(SampleDownloadDescriptor, Stream)?>((desc1, new MemoryStream(compressed1))));
        repo.OpenCompressedBlobStreamAsync(id2, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<(SampleDownloadDescriptor, Stream)?>((desc2, new MemoryStream(compressed2))));

        var downloadService = new SampleDownloadService(repo, compression);

        // 1. Verify exact HTTP byte-range decompression slicing
        await using var rangeOut = new MemoryStream();
        await downloadService.StreamDecompressedRangeAsync(id1, rangeOut, startByte: 10, length: 24);
        Assert.Equal(payload1.AsSpan(10, 24).ToArray(), rangeOut.ToArray());

        // 2. Verify streaming batch ZIP with duplicate filename disambiguation
        await using var zipStream = new MemoryStream();
        await downloadService.WriteBatchZipAsync([id1, id2], zipStream);

        zipStream.Position = 0;
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        Assert.Equal(2, archive.Entries.Count);
        Assert.Contains(archive.Entries, e => e.Name == "snare.wav");
        Assert.Contains(archive.Entries, e => e.Name == "snare (2).wav");

        using var extracted1 = new MemoryStream();
        await archive.GetEntry("snare.wav")!.Open().CopyToAsync(extracted1);
        Assert.Equal(payload1, extracted1.ToArray());
    }

    [Fact]
    public async Task FolderScannerService_ScansSupportedAudioFilesAndSkipsUnsupportedAndDuplicates()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"samplevault_scan_test_{Guid.NewGuid():N}");
        var subDir = Path.Combine(tempRoot, "kicks");
        Directory.CreateDirectory(subDir);

        try
        {
            var wav1 = SyntheticAudioBuilder.CreateWav16BitPcm([0.1f, -0.1f, 0.2f, -0.2f], 44100, 1);
            var wav2 = SyntheticAudioBuilder.CreateWav16BitPcm([0.3f, -0.4f, 0.5f, -0.6f], 44100, 1);

            await File.WriteAllBytesAsync(Path.Combine(tempRoot, "loop.wav"), wav1);
            await File.WriteAllBytesAsync(Path.Combine(subDir, "kick_01.wav"), wav2);
            await File.WriteAllTextAsync(Path.Combine(tempRoot, "readme.txt"), "not an audio sample");

            var folder = new WatchedFolder
            {
                Id = Guid.NewGuid(),
                Name = "Test Pack",
                Path = tempRoot,
                IncludeSubdirectories = true,
                IsEnabled = true,
                DefaultTags = ["pack"]
            };

            var folderRepo = Substitute.For<IWatchedFolderRepository>();
            folderRepo.GetByIdAsync(folder.Id, Arg.Any<CancellationToken>()).Returns(folder);

            var importedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sampleRepo = Substitute.For<ISampleRepository>();
            sampleRepo.GetBySourceFilePathAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => importedPaths.Contains(ci.Arg<string>()) ? new Sample() : null);

            var ingestion = Substitute.For<ISampleIngestionService>();
            ingestion.IngestAsync(Arg.Any<SampleIngestionRequest>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var req = ci.Arg<SampleIngestionRequest>();
                    if (req.SourceFilePath is not null)
                    {
                        importedPaths.Add(req.SourceFilePath);
                    }

                    return new SampleIngestionResult(new Sample { Name = req.FileName }, IsDuplicate: false);
                });

            var scanner = new FolderScannerService(
                folderRepo,
                sampleRepo,
                ingestion,
                Microsoft.Extensions.Options.Options.Create(new FolderScannerOptions
                {
                    FileStabilityCheckDelayMs = 0,
                    SupportedExtensions = [".wav", ".mp3", ".flac"]
                }),
                NullLogger<FolderScannerService>.Instance);

            var firstScan = await scanner.ScanFolderAsync(folder.Id);
            Assert.Equal(2, firstScan.FilesFound);
            Assert.Equal(2, firstScan.FilesImported);
            Assert.Equal(0, firstScan.DuplicatesSkipped);
            Assert.Equal(0, firstScan.ErrorsCount);

            // Second scan should skip already-imported paths cleanly
            var secondScan = await scanner.ScanFolderAsync(folder.Id);
            Assert.Equal(2, secondScan.FilesFound);
            Assert.Equal(0, secondScan.FilesImported);
            Assert.Equal(2, secondScan.DuplicatesSkipped);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
