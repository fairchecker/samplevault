using System.Threading.Channels;
using Npgsql;
using SampleVault.Application.Abstractions;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.Infrastructure.Persistence;

/// <summary>
/// Thread-safe persistent PostgreSQL processing queue backed by <c>FOR UPDATE SKIP LOCKED</c>
/// with an in-process <see cref="Channel{T}"/> wake-up signal for sub-millisecond job pickup.
/// </summary>
public sealed class PostgresProcessingQueue(NpgsqlDataSource dataSource) : IProcessingQueue
{
    private readonly Channel<Guid> _signalChannel = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(2048)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = false
        });

    public void NotifyNewWork(Guid sampleId)
    {
        _signalChannel.Writer.TryWrite(sampleId);
    }

    public async Task WaitForWorkAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(timeout);

        try
        {
            await _signalChannel.Reader.ReadAsync(delayCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Normal polling wakeup timeout
        }
    }

    public async Task<SampleProcessingJob?> ClaimNextJobAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var lockedUntil = now.Add(leaseDuration);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            WITH next_job AS (
                SELECT id
                FROM sample_processing_jobs
                WHERE (status = 'Pending' AND next_attempt_at_utc <= @now)
                   OR (status = 'Processing' AND locked_until_utc IS NOT NULL AND locked_until_utc <= @now)
                ORDER BY next_attempt_at_utc ASC, created_at_utc ASC
                FOR UPDATE SKIP LOCKED
                LIMIT 1
            )
            UPDATE sample_processing_jobs j
            SET status = 'Processing',
                attempt_count = j.attempt_count + 1,
                locked_until_utc = @lockedUntil,
                worker_id = @workerId
            FROM next_job
            WHERE j.id = next_job.id
            RETURNING j.id,
                      j.sample_id,
                      j.status,
                      j.attempt_count,
                      j.max_attempts,
                      j.last_error,
                      j.created_at_utc,
                      j.next_attempt_at_utc,
                      j.locked_until_utc,
                      j.worker_id,
                      j.completed_at_utc;
            """;

        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("lockedUntil", lockedUntil);
        command.Parameters.AddWithValue("workerId", workerId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var job = new SampleProcessingJob
        {
            Id = reader.GetGuid(0),
            SampleId = reader.GetGuid(1),
            Status = Enum.Parse<ProcessingStatus>(reader.GetString(2), ignoreCase: true),
            AttemptCount = reader.GetInt32(3),
            MaxAttempts = reader.GetInt32(4),
            LastError = reader.IsDBNull(5) ? null : reader.GetString(5),
            CreatedAtUtc = reader.GetFieldValue<DateTimeOffset>(6),
            NextAttemptAtUtc = reader.GetFieldValue<DateTimeOffset>(7),
            LockedUntilUtc = reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
            WorkerId = reader.IsDBNull(9) ? null : reader.GetString(9),
            CompletedAtUtc = reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10)
        };

        await reader.CloseAsync();

        await using var updateSampleCmd = connection.CreateCommand();
        updateSampleCmd.CommandText = """
            UPDATE samples
            SET processing_status = 'Processing',
                updated_at_utc = @now
            WHERE id = @sampleId;
            """;
        updateSampleCmd.Parameters.AddWithValue("now", now);
        updateSampleCmd.Parameters.AddWithValue("sampleId", job.SampleId);
        await updateSampleCmd.ExecuteNonQueryAsync(cancellationToken);

        return job;
    }

    public async Task MarkCompletedAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sample_processing_jobs
            SET status = 'Completed',
                locked_until_utc = NULL,
                last_error = NULL,
                completed_at_utc = @now
            WHERE id = @jobId;
            """;
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("jobId", jobId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkFailedOrRetryAsync(
        Guid jobId,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        var truncatedError = errorMessage.Length > 2000 ? errorMessage[..2000] : errorMessage;
        var now = DateTimeOffset.UtcNow;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sample_processing_jobs
            SET status = CASE WHEN attempt_count >= max_attempts THEN 'Failed' ELSE 'Pending' END,
                last_error = @error,
                locked_until_utc = NULL,
                next_attempt_at_utc = CASE
                    WHEN attempt_count >= max_attempts THEN next_attempt_at_utc
                    ELSE @now + make_interval(secs => LEAST(300, POWER(2, attempt_count) * 5))
                END
            WHERE id = @jobId;
            """;
        command.Parameters.AddWithValue("error", truncatedError);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("jobId", jobId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> EnqueueReprocessAsync(Guid sampleId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);

        await using var sampleCmd = connection.CreateCommand();
        sampleCmd.Transaction = tx;
        sampleCmd.CommandText = """
            UPDATE samples
            SET processing_status = 'Pending',
                processing_error = NULL,
                updated_at_utc = @now
            WHERE id = @sampleId;
            """;
        sampleCmd.Parameters.AddWithValue("now", now);
        sampleCmd.Parameters.AddWithValue("sampleId", sampleId);

        var updated = await sampleCmd.ExecuteNonQueryAsync(cancellationToken);
        if (updated == 0)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        await using var jobCmd = connection.CreateCommand();
        jobCmd.Transaction = tx;
        jobCmd.CommandText = """
            INSERT INTO sample_processing_jobs (
                id, sample_id, status, attempt_count, max_attempts,
                last_error, created_at_utc, next_attempt_at_utc, locked_until_utc, worker_id, completed_at_utc
            )
            VALUES (
                @jobId, @sampleId, 'Pending', 0, 3,
                NULL, @now, @now, NULL, NULL, NULL
            )
            ON CONFLICT (sample_id) DO UPDATE
            SET status = 'Pending',
                attempt_count = 0,
                last_error = NULL,
                next_attempt_at_utc = @now,
                locked_until_utc = NULL,
                worker_id = NULL,
                completed_at_utc = NULL;
            """;
        jobCmd.Parameters.AddWithValue("jobId", Guid.NewGuid());
        jobCmd.Parameters.AddWithValue("sampleId", sampleId);
        jobCmd.Parameters.AddWithValue("now", now);
        await jobCmd.ExecuteNonQueryAsync(cancellationToken);

        await tx.CommitAsync(cancellationToken);
        NotifyNewWork(sampleId);
        return true;
    }
}
