using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.IntegrationTests;

public sealed class SampleVaultWebApplicationFactory : WebApplicationFactory<Program>
{
    public InMemorySampleStore Store { get; } = new();
    public InMemoryProcessingQueue Queue { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:AutoMigrate"] = "false",
                ["FolderScanner:Enabled"] = "false",
                ["AudioProcessing:Enabled"] = "true",
                ["AudioProcessing:MaxDegreeOfParallelism"] = "2",
                ["AudioProcessing:PollIntervalSeconds"] = "1",
                ["Compression:DefaultAlgorithm"] = "Lz4"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ISampleRepository>();
            services.RemoveAll<IWatchedFolderRepository>();
            services.RemoveAll<IProcessingQueue>();

            services.AddSingleton(Store);
            services.AddSingleton<ISampleRepository>(Store);
            services.AddSingleton<IWatchedFolderRepository>(Store);
            services.AddSingleton<IProcessingQueue>(Queue);
        });
    }
}

public sealed class InMemorySampleStore : ISampleRepository, IWatchedFolderRepository
{
    private readonly ConcurrentDictionary<Guid, Sample> _samples = new();
    private readonly ConcurrentDictionary<Guid, SampleBlob> _blobs = new();
    private readonly ConcurrentDictionary<Guid, SampleWaveform> _waveforms = new();
    private readonly ConcurrentDictionary<Guid, WatchedFolder> _folders = new();

    public ConcurrentQueue<SampleProcessingJob> Jobs { get; } = new();

    public Task<Sample?> GetByIdAsync(Guid id, bool includeWaveform = false, CancellationToken cancellationToken = default)
    {
        if (!_samples.TryGetValue(id, out var sample))
        {
            return Task.FromResult<Sample?>(null);
        }

        if (includeWaveform && _waveforms.TryGetValue(id, out var wf))
        {
            sample.Waveform = wf;
        }

        return Task.FromResult<Sample?>(sample);
    }

    public Task<Sample?> GetBySha256Async(string sha256Hash, CancellationToken cancellationToken = default) =>
        Task.FromResult(_samples.Values.FirstOrDefault(s => s.Sha256Hash == sha256Hash));

    public Task<Sample?> GetBySourceFilePathAsync(string sourceFilePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(_samples.Values.FirstOrDefault(s =>
            string.Equals(s.SourceFilePath, sourceFilePath, StringComparison.OrdinalIgnoreCase)));

    public Task<SampleWaveform?> GetWaveformAsync(Guid sampleId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_waveforms.TryGetValue(sampleId, out var wf) ? wf : null);

    public Task<SampleDownloadDescriptor?> GetDownloadDescriptorAsync(Guid sampleId, CancellationToken cancellationToken = default)
    {
        if (!_samples.TryGetValue(sampleId, out var s))
        {
            return Task.FromResult<SampleDownloadDescriptor?>(null);
        }

        return Task.FromResult<SampleDownloadDescriptor?>(new SampleDownloadDescriptor(
            s.Id,
            s.OriginalFileName,
            s.ContentType,
            s.Sha256Hash,
            s.OriginalSizeBytes,
            s.CompressedSizeBytes,
            s.CompressionAlgorithm,
            s.UpdatedAtUtc));
    }

    public Task<PagedResult<Sample>> QueryAsync(SampleQueryFilter filter, CancellationToken cancellationToken = default)
    {
        IEnumerable<Sample> query = _samples.Values;

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            query = query.Where(s => s.Name.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.MinBpm.HasValue)
        {
            query = query.Where(s => s.Bpm >= filter.MinBpm.Value);
        }

        if (filter.MaxBpm.HasValue)
        {
            query = query.Where(s => s.Bpm <= filter.MaxBpm.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.MusicalKey))
        {
            query = query.Where(s => string.Equals(s.MusicalKey, filter.MusicalKey, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.CamelotKey))
        {
            query = query.Where(s => string.Equals(s.CamelotKey, filter.CamelotKey, StringComparison.OrdinalIgnoreCase));
        }

        var list = query.OrderByDescending(s => s.CreatedAtUtc).ToList();
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var items = list.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return Task.FromResult(new PagedResult<Sample>(items, page, pageSize, list.Count));
    }

    public Task AddSampleWithBlobAndJobAsync(
        Sample sample,
        SampleBlob blob,
        SampleProcessingJob job,
        CancellationToken cancellationToken = default)
    {
        _samples[sample.Id] = sample;
        _blobs[sample.Id] = blob;
        Jobs.Enqueue(job);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Sample sample, CancellationToken cancellationToken = default)
    {
        _samples[sample.Id] = sample;
        return Task.CompletedTask;
    }

    public Task SaveAnalysisResultAsync(
        Guid sampleId,
        AudioAnalysisResult analysisResult,
        CancellationToken cancellationToken = default)
    {
        if (!_samples.TryGetValue(sampleId, out var sample))
        {
            return Task.CompletedTask;
        }

        var now = DateTimeOffset.UtcNow;
        sample.ApplyAnalysisResult(
            analysisResult.Metadata.DurationSeconds,
            analysisResult.Metadata.SampleRate,
            analysisResult.Metadata.Channels,
            analysisResult.Metadata.BitDepth,
            analysisResult.Metadata.AudioCodec,
            analysisResult.Bpm,
            analysisResult.Key,
            now);

        _waveforms[sampleId] = new SampleWaveform
        {
            SampleId = sampleId,
            BucketCount = analysisResult.Waveform.BucketCount,
            Peaks = analysisResult.Waveform.Peaks,
            Rms = analysisResult.Waveform.Rms,
            DurationSeconds = analysisResult.Waveform.DurationSeconds,
            GeneratedAtUtc = now
        };

        return Task.CompletedTask;
    }

    public Task MarkProcessingFailedAsync(Guid sampleId, string errorMessage, CancellationToken cancellationToken = default)
    {
        if (_samples.TryGetValue(sampleId, out var sample))
        {
            sample.MarkProcessingFailed(errorMessage, DateTimeOffset.UtcNow);
        }

        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        _blobs.TryRemove(id, out _);
        _waveforms.TryRemove(id, out _);
        return Task.FromResult(_samples.TryRemove(id, out _));
    }

    public Task<(SampleDownloadDescriptor Descriptor, Stream CompressedStream)?> OpenCompressedBlobStreamAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default)
    {
        if (!_samples.TryGetValue(sampleId, out var s) || !_blobs.TryGetValue(sampleId, out var blob))
        {
            return Task.FromResult<(SampleDownloadDescriptor, Stream)?>(null);
        }

        var descriptor = new SampleDownloadDescriptor(
            s.Id,
            s.OriginalFileName,
            s.ContentType,
            s.Sha256Hash,
            blob.OriginalSizeBytes,
            blob.CompressedSizeBytes,
            blob.Algorithm,
            s.UpdatedAtUtc);

        return Task.FromResult<(SampleDownloadDescriptor, Stream)?>((descriptor, new MemoryStream(blob.CompressedData, writable: false)));
    }

    public Task<LibraryStats> GetLibraryStatsAsync(CancellationToken cancellationToken = default)
    {
        var all = _samples.Values.ToList();
        var orig = all.Sum(s => s.OriginalSizeBytes);
        var comp = all.Sum(s => s.CompressedSizeBytes);

        return Task.FromResult(new LibraryStats(
            TotalSamples: all.Count,
            PendingSamples: all.Count(s => s.ProcessingStatus == ProcessingStatus.Pending),
            ProcessingSamples: all.Count(s => s.ProcessingStatus == ProcessingStatus.Processing),
            CompletedSamples: all.Count(s => s.ProcessingStatus == ProcessingStatus.Completed),
            FailedSamples: all.Count(s => s.ProcessingStatus == ProcessingStatus.Failed),
            TotalOriginalBytes: orig,
            TotalCompressedBytes: comp,
            SavedBytes: Math.Max(0, orig - comp),
            AverageCompressionRatio: orig > 0 ? Math.Round((double)comp / orig, 4) : 1.0,
            WatchedFoldersCount: _folders.Count,
            ActiveDefaultCodec: CompressionAlgorithm.Lz4,
            ByCodec: all.GroupBy(s => s.CompressionAlgorithm.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            ByExtension: all.GroupBy(s => s.Extension).ToDictionary(g => g.Key, g => g.Count())));
    }

    Task<IReadOnlyList<WatchedFolder>> IWatchedFolderRepository.GetAllAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WatchedFolder>>(_folders.Values.ToList());

    Task<IReadOnlyList<WatchedFolder>> IWatchedFolderRepository.GetEnabledAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WatchedFolder>>(_folders.Values.Where(f => f.IsEnabled).ToList());

    Task<WatchedFolder?> IWatchedFolderRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_folders.TryGetValue(id, out var f) ? f : null);

    Task<WatchedFolder?> IWatchedFolderRepository.GetByPathAsync(string normalizedPath, CancellationToken cancellationToken) =>
        Task.FromResult(_folders.Values.FirstOrDefault(f =>
            string.Equals(f.Path, normalizedPath, StringComparison.OrdinalIgnoreCase)));

    Task IWatchedFolderRepository.AddAsync(WatchedFolder folder, CancellationToken cancellationToken)
    {
        _folders[folder.Id] = folder;
        return Task.CompletedTask;
    }

    Task IWatchedFolderRepository.UpdateAsync(WatchedFolder folder, CancellationToken cancellationToken)
    {
        _folders[folder.Id] = folder;
        return Task.CompletedTask;
    }

    Task<bool> IWatchedFolderRepository.DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_folders.TryRemove(id, out _));
}

public sealed class InMemoryProcessingQueue : IProcessingQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();
    private readonly ConcurrentQueue<Guid> _pendingSampleIds = new();

    public void NotifyNewWork(Guid sampleId)
    {
        _pendingSampleIds.Enqueue(sampleId);
        _channel.Writer.TryWrite(sampleId);
    }

    public async Task WaitForWorkAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await _channel.Reader.ReadAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    public Task<SampleProcessingJob?> ClaimNextJobAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        if (!_pendingSampleIds.TryDequeue(out var sampleId))
        {
            return Task.FromResult<SampleProcessingJob?>(null);
        }

        return Task.FromResult<SampleProcessingJob?>(new SampleProcessingJob
        {
            Id = Guid.NewGuid(),
            SampleId = sampleId,
            Status = ProcessingStatus.Processing,
            AttemptCount = 1,
            MaxAttempts = 3,
            WorkerId = workerId
        });
    }

    public Task MarkCompletedAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task MarkFailedOrRetryAsync(Guid jobId, string errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<bool> EnqueueReprocessAsync(Guid sampleId, CancellationToken cancellationToken = default)
    {
        NotifyNewWork(sampleId);
        return Task.FromResult(true);
    }
}
