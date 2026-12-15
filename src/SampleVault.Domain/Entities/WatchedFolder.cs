namespace SampleVault.Domain.Entities;

public sealed class WatchedFolder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IncludeSubdirectories { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public string[] DefaultTags { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastScannedAtUtc { get; set; }
    public int LastScanFilesFound { get; set; }
    public int LastScanFilesImported { get; set; }
    public string? LastScanError { get; set; }

    public ICollection<Sample> Samples { get; set; } = [];
}
