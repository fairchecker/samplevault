using System.ComponentModel.DataAnnotations;
using SampleVault.Application.Models;
using SampleVault.Domain.Entities;

namespace SampleVault.Api.Contracts;

public sealed record CreateWatchedFolderRequest(
    [Required, MaxLength(256)] string Name,
    [Required, MaxLength(1024)] string Path,
    bool IncludeSubdirectories = true,
    bool IsEnabled = true,
    string[]? DefaultTags = null,
    bool ScanImmediately = true);

public sealed record UpdateWatchedFolderRequest(
    [MaxLength(256)] string? Name,
    bool? IncludeSubdirectories,
    bool? IsEnabled,
    string[]? DefaultTags);

public sealed record WatchedFolderResponse(
    Guid Id,
    string Name,
    string Path,
    bool IncludeSubdirectories,
    bool IsEnabled,
    string[] DefaultTags,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastScannedAtUtc,
    int LastScanFilesFound,
    int LastScanFilesImported,
    string? LastScanError)
{
    public static WatchedFolderResponse FromEntity(WatchedFolder folder) =>
        new(
            folder.Id,
            folder.Name,
            folder.Path,
            folder.IncludeSubdirectories,
            folder.IsEnabled,
            folder.DefaultTags,
            folder.CreatedAtUtc,
            folder.LastScannedAtUtc,
            folder.LastScanFilesFound,
            folder.LastScanFilesImported,
            folder.LastScanError);
}

public sealed record SystemStatsResponse(
    LibraryStats Library,
    int ProcessingParallelism,
    bool FfmpegAvailable,
    bool FolderScannerEnabled,
    string[] SupportedExtensions);
