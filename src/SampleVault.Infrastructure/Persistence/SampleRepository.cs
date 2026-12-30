using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;
using SampleVault.Application.Utilities;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;
using SampleVault.Domain.ValueObjects;

namespace SampleVault.Infrastructure.Persistence;

public sealed class SampleRepository(
    SampleVaultDbContext dbContext,
    NpgsqlDataSource dataSource,
    IOptionsMonitor<CompressionOptions> compressionOptions) : ISampleRepository
{
    public async Task<Sample?> GetByIdAsync(
        Guid id,
        bool includeWaveform = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Sample> query = dbContext.Samples.AsNoTracking();
        if (includeWaveform)
        {
            query = query.Include(s => s.Waveform);
        }

        return await query.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public Task<Sample?> GetBySha256Async(string sha256Hash, CancellationToken cancellationToken = default) =>
        dbContext.Samples
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Sha256Hash == sha256Hash, cancellationToken);

    public Task<Sample?> GetBySourceFilePathAsync(string sourceFilePath, CancellationToken cancellationToken = default) =>
        dbContext.Samples
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SourceFilePath == sourceFilePath, cancellationToken);

    public Task<SampleWaveform?> GetWaveformAsync(Guid sampleId, CancellationToken cancellationToken = default) =>
        dbContext.SampleWaveforms
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.SampleId == sampleId, cancellationToken);

    public async Task<SampleDownloadDescriptor?> GetDownloadDescriptorAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.Samples
            .AsNoTracking()
            .Where(s => s.Id == sampleId)
            .Select(s => new SampleDownloadDescriptor(
                s.Id,
                s.OriginalFileName,
                s.ContentType,
                s.Sha256Hash,
                s.OriginalSizeBytes,
                s.CompressedSizeBytes,
                s.CompressionAlgorithm,
                s.UpdatedAtUtc))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResult<Sample>> QueryAsync(
        SampleQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        IQueryable<Sample> query = dbContext.Samples.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{filter.Search.Trim()}%";
            query = query.Where(s =>
                EF.Functions.ILike(s.Name, pattern) ||
                EF.Functions.ILike(s.OriginalFileName, pattern));
        }

        if (filter.Tags is { Length: > 0 })
        {
            var normalizedTags = AudioContentTypes.NormalizeTags(filter.Tags);
            if (normalizedTags.Length > 0)
            {
                // Translates to PostgreSQL array containment (`tags @> ARRAY[...]`) backed by GIN index
                query = query.Where(s => normalizedTags.All(t => s.Tags.Contains(t)));
            }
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
            var normalizedKey = MusicalKey.NormalizeQueryKey(filter.MusicalKey);
            query = query.Where(s => s.MusicalKey != null && EF.Functions.ILike(s.MusicalKey, normalizedKey));
        }

        if (!string.IsNullOrWhiteSpace(filter.CamelotKey))
        {
            var camelot = filter.CamelotKey.Trim().ToUpperInvariant();
            query = query.Where(s => s.CamelotKey == camelot);
        }

        if (!string.IsNullOrWhiteSpace(filter.Extension))
        {
            var ext = AudioContentTypes.NormalizeExtension(filter.Extension);
            query = query.Where(s => s.Extension == ext);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(s => s.ProcessingStatus == filter.Status.Value);
        }

        if (filter.WatchedFolderId.HasValue)
        {
            query = query.Where(s => s.WatchedFolderId == filter.WatchedFolderId.Value);
        }

        if (filter.IsLoop.HasValue)
        {
            query = query.Where(s => s.IsLoop == filter.IsLoop.Value);
        }

        if (filter.MinDurationSeconds.HasValue)
        {
            query = query.Where(s => s.DurationSeconds >= filter.MinDurationSeconds.Value);
        }

        if (filter.MaxDurationSeconds.HasValue)
        {
            query = query.Where(s => s.DurationSeconds <= filter.MaxDurationSeconds.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = (filter.SortBy?.ToLowerInvariant(), filter.SortDescending) switch
        {
            ("name", true) => query.OrderByDescending(s => s.Name),
            ("name", false) => query.OrderBy(s => s.Name),
            ("bpm", true) => query.OrderByDescending(s => s.Bpm),
            ("bpm", false) => query.OrderBy(s => s.Bpm),
            ("duration", true) => query.OrderByDescending(s => s.DurationSeconds),
            ("duration", false) => query.OrderBy(s => s.DurationSeconds),
            ("size", true) => query.OrderByDescending(s => s.OriginalSizeBytes),
            ("size", false) => query.OrderBy(s => s.OriginalSizeBytes),
            ("key", true) => query.OrderByDescending(s => s.MusicalKey),
            ("key", false) => query.OrderBy(s => s.MusicalKey),
            (_, false) => query.OrderBy(s => s.CreatedAtUtc),
            _ => query.OrderByDescending(s => s.CreatedAtUtc)
        };

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Sample>(items, page, pageSize, totalCount);
    }

    public async Task AddSampleWithBlobAndJobAsync(
        Sample sample,
        SampleBlob blob,
        SampleProcessingJob job,
        CancellationToken cancellationToken = default)
    {
        dbContext.Samples.Add(sample);
        dbContext.SampleBlobs.Add(blob);
        dbContext.ProcessingJobs.Add(job);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Sample sample, CancellationToken cancellationToken = default)
    {
        sample.UpdatedAtUtc = DateTimeOffset.UtcNow;
        dbContext.Samples.Update(sample);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveAnalysisResultAsync(
        Guid sampleId,
        AudioAnalysisResult analysisResult,
        CancellationToken cancellationToken = default)
    {
        var sample = await dbContext.Samples
            .Include(s => s.Waveform)
            .FirstOrDefaultAsync(s => s.Id == sampleId, cancellationToken);

        if (sample is null)
        {
            return;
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

        if (sample.Waveform is null)
        {
            dbContext.SampleWaveforms.Add(new SampleWaveform
            {
                SampleId = sampleId,
                BucketCount = analysisResult.Waveform.BucketCount,
                Peaks = analysisResult.Waveform.Peaks,
                Rms = analysisResult.Waveform.Rms,
                DurationSeconds = analysisResult.Waveform.DurationSeconds,
                GeneratedAtUtc = now
            });
        }
        else
        {
            sample.Waveform.BucketCount = analysisResult.Waveform.BucketCount;
            sample.Waveform.Peaks = analysisResult.Waveform.Peaks;
            sample.Waveform.Rms = analysisResult.Waveform.Rms;
            sample.Waveform.DurationSeconds = analysisResult.Waveform.DurationSeconds;
            sample.Waveform.GeneratedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task MarkProcessingFailedAsync(
        Guid sampleId,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        var sample = await dbContext.Samples.FirstOrDefaultAsync(s => s.Id == sampleId, cancellationToken);
        if (sample is null)
        {
            return;
        }

        sample.MarkProcessingFailed(errorMessage, DateTimeOffset.UtcNow);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await dbContext.Samples
            .Where(s => s.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted > 0;
    }

    public async Task<(SampleDownloadDescriptor Descriptor, Stream CompressedStream)?> OpenCompressedBlobStreamAsync(
        Guid sampleId,
        CancellationToken cancellationToken = default)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        NpgsqlCommand? command = null;
        NpgsqlDataReader? reader = null;

        try
        {
            command = connection.CreateCommand();
            command.CommandText = """
                SELECT s.id,
                       s.original_file_name,
                       s.content_type,
                       s.sha256_hash,
                       b.original_size_bytes,
                       b.compressed_size_bytes,
                       b.algorithm,
                       s.updated_at_utc,
                       b.compressed_data
                FROM samples s
                INNER JOIN sample_blobs b ON b.sample_id = s.id
                WHERE s.id = @id
                """;
            command.Parameters.AddWithValue("id", sampleId);

            reader = await command.ExecuteReaderAsync(
                CommandBehavior.SequentialAccess | CommandBehavior.SingleRow,
                cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                await reader.DisposeAsync();
                await command.DisposeAsync();
                await connection.DisposeAsync();
                return null;
            }

            var id = reader.GetGuid(0);
            var fileName = reader.GetString(1);
            var contentType = reader.GetString(2);
            var sha256 = reader.GetString(3);
            var originalSize = reader.GetInt64(4);
            var compressedSize = reader.GetInt64(5);
            var algorithmStr = reader.GetString(6);
            var updatedAt = reader.GetFieldValue<DateTimeOffset>(7);

            var algorithm = Enum.TryParse<CompressionAlgorithm>(algorithmStr, ignoreCase: true, out var parsed)
                ? parsed
                : CompressionAlgorithm.Lz4;

            var descriptor = new SampleDownloadDescriptor(
                id,
                fileName,
                contentType,
                sha256,
                originalSize,
                compressedSize,
                algorithm,
                updatedAt);

            var rawStream = reader.GetStream(8);
            var ownedStream = new OwnedPostgreSqlBlobStream(rawStream, reader, command, connection);
            return (descriptor, ownedStream);
        }
        catch
        {
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }

            if (command is not null)
            {
                await command.DisposeAsync();
            }

            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<LibraryStats> GetLibraryStatsAsync(CancellationToken cancellationToken = default)
    {
        var samples = dbContext.Samples.AsNoTracking();

        var statusCounts = await samples
            .GroupBy(s => s.ProcessingStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var totalOriginal = await samples.SumAsync(s => (long?)s.OriginalSizeBytes, cancellationToken) ?? 0L;
        var totalCompressed = await samples.SumAsync(s => (long?)s.CompressedSizeBytes, cancellationToken) ?? 0L;

        var byCodec = await samples
            .GroupBy(s => s.CompressionAlgorithm)
            .Select(g => new { Codec = g.Key.ToString(), Count = g.Count() })
            .ToDictionaryAsync(x => x.Codec, x => x.Count, cancellationToken);

        var byExtension = await samples
            .GroupBy(s => s.Extension)
            .Select(g => new { Ext = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Ext, x => x.Count, cancellationToken);

        var watchedFoldersCount = await dbContext.WatchedFolders.AsNoTracking().CountAsync(cancellationToken);

        int CountFor(ProcessingStatus st) => statusCounts.FirstOrDefault(x => x.Status == st)?.Count ?? 0;

        var total = statusCounts.Sum(x => x.Count);
        var saved = Math.Max(0L, totalOriginal - totalCompressed);
        var ratio = totalOriginal > 0 ? Math.Round((double)totalCompressed / totalOriginal, 4) : 1.0;

        return new LibraryStats(
            TotalSamples: total,
            PendingSamples: CountFor(ProcessingStatus.Pending),
            ProcessingSamples: CountFor(ProcessingStatus.Processing),
            CompletedSamples: CountFor(ProcessingStatus.Completed),
            FailedSamples: CountFor(ProcessingStatus.Failed),
            TotalOriginalBytes: totalOriginal,
            TotalCompressedBytes: totalCompressed,
            SavedBytes: saved,
            AverageCompressionRatio: ratio,
            WatchedFoldersCount: watchedFoldersCount,
            ActiveDefaultCodec: compressionOptions.CurrentValue.DefaultAlgorithm,
            ByCodec: byCodec,
            ByExtension: byExtension);
    }

    private sealed class OwnedPostgreSqlBlobStream(
        Stream inner,
        NpgsqlDataReader reader,
        NpgsqlCommand command,
        NpgsqlConnection connection) : Stream
    {
        private bool _disposed;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                inner.Dispose();
                reader.Dispose();
                command.Dispose();
                connection.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                await inner.DisposeAsync();
                await reader.DisposeAsync();
                await command.DisposeAsync();
                await connection.DisposeAsync();
            }

            await base.DisposeAsync();
        }
    }
}
