using SampleVault.Domain.Entities;

namespace SampleVault.Application.Abstractions;

public interface IProcessingQueue
{
    /// <summary>
    /// Notifies waiting background worker loops that new jobs are available.
    /// </summary>
    void NotifyNewWork(Guid sampleId);

    /// <summary>
    /// Waits until either a new work signal arrives or the polling timeout elapses.
    /// </summary>
    Task WaitForWorkAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically claims the next eligible job from PostgreSQL using FOR UPDATE SKIP LOCKED.
    /// </summary>
    Task<SampleProcessingJob?> ClaimNextJobAsync(
        string workerId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    Task MarkCompletedAsync(Guid jobId, CancellationToken cancellationToken = default);

    Task MarkFailedOrRetryAsync(
        Guid jobId,
        string errorMessage,
        CancellationToken cancellationToken = default);

    Task<bool> EnqueueReprocessAsync(Guid sampleId, CancellationToken cancellationToken = default);
}
