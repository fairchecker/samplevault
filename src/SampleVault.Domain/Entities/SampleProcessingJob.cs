using SampleVault.Domain.Enums;

namespace SampleVault.Domain.Entities;

public sealed class SampleProcessingJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SampleId { get; set; }
    public ProcessingStatus Status { get; set; } = ProcessingStatus.Pending;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset NextAttemptAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LockedUntilUtc { get; set; }
    public string? WorkerId { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }

    public Sample Sample { get; set; } = null!;
}
