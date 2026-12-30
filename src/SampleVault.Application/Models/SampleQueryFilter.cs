using SampleVault.Domain.Enums;

namespace SampleVault.Application.Models;

public sealed class SampleQueryFilter
{
    public string? Search { get; set; }
    public string[]? Tags { get; set; }
    public double? MinBpm { get; set; }
    public double? MaxBpm { get; set; }
    public string? MusicalKey { get; set; }
    public string? CamelotKey { get; set; }
    public string? Extension { get; set; }
    public ProcessingStatus? Status { get; set; }
    public Guid? WatchedFolderId { get; set; }
    public bool? IsLoop { get; set; }
    public double? MinDurationSeconds { get; set; }
    public double? MaxDurationSeconds { get; set; }
    public string? SortBy { get; set; } = "createdAt";
    public bool SortDescending { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}
