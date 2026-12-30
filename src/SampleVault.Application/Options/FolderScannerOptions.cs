namespace SampleVault.Application.Options;

public sealed class FolderScannerOptions
{
    public const string SectionName = "FolderScanner";

    public bool Enabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 30;
    public bool EnableFileSystemWatcher { get; set; } = true;
    public int DebounceMilliseconds { get; set; } = 750;
    public int FileStabilityCheckDelayMs { get; set; } = 250;
    public int MaxConcurrentImports { get; set; } = 4;

    public string[] SupportedExtensions { get; set; } =
    [
        ".wav", ".mp3", ".flac", ".ogg", ".aiff", ".aif", ".m4a", ".opus", ".wma"
    ];

    public List<SeedWatchedFolderConfig> SeedFolders { get; set; } = [];
}

public sealed class SeedWatchedFolderConfig
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IncludeSubdirectories { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public string[] DefaultTags { get; set; } = [];
}
