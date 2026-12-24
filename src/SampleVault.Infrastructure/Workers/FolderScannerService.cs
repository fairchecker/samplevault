using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Options;
using SampleVault.Application.Utilities;
using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.Infrastructure.Workers;

public sealed class FolderScannerService(
    IWatchedFolderRepository watchedFolderRepository,
    ISampleRepository sampleRepository,
    ISampleIngestionService ingestionService,
    IOptions<FolderScannerOptions> options,
    ILogger<FolderScannerService> logger) : IFolderScannerService
{
    public async Task EnsureSeedFoldersAsync(CancellationToken cancellationToken = default)
    {
        var seeds = options.Value.SeedFolders;
        if (seeds is null || seeds.Count == 0)
        {
            return;
        }

        foreach (var seed in seeds)
        {
            if (string.IsNullOrWhiteSpace(seed.Path))
            {
                continue;
            }

            var normalizedPath = NormalizeFolderPath(seed.Path);
            var existing = await watchedFolderRepository.GetByPathAsync(normalizedPath, cancellationToken);
            if (existing is not null)
            {
                continue;
            }

            var folder = new WatchedFolder
            {
                Id = Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(seed.Name) ? Path.GetFileName(normalizedPath) : seed.Name.Trim(),
                Path = normalizedPath,
                IncludeSubdirectories = seed.IncludeSubdirectories,
                IsEnabled = seed.IsEnabled,
                DefaultTags = AudioContentTypes.NormalizeTags(seed.DefaultTags),
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            await watchedFolderRepository.AddAsync(folder, cancellationToken);
            logger.LogInformation("Registered configured seed watched folder '{Name}' at '{Path}'.", folder.Name, folder.Path);
        }
    }

    public async Task<IReadOnlyList<FolderScanSummary>> ScanAllEnabledFoldersAsync(
        CancellationToken cancellationToken = default)
    {
        var folders = await watchedFolderRepository.GetEnabledAsync(cancellationToken);
        var summaries = new List<FolderScanSummary>(folders.Count);

        foreach (var folder in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            summaries.Add(await ScanFolderInternalAsync(folder, cancellationToken));
        }

        return summaries;
    }

    public async Task<FolderScanSummary> ScanFolderAsync(
        Guid folderId,
        CancellationToken cancellationToken = default)
    {
        var folder = await watchedFolderRepository.GetByIdAsync(folderId, cancellationToken)
            ?? throw new KeyNotFoundException($"Watched folder '{folderId}' was not found.");

        return await ScanFolderInternalAsync(folder, cancellationToken);
    }

    public async Task<bool> TryImportSingleFileAsync(
        Guid folderId,
        string filePath,
        string[] defaultTags,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupportedAudioFile(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        var fullPath = Path.GetFullPath(filePath);
        if (!await WaitForFileStabilityAsync(fullPath, cancellationToken))
        {
            return false;
        }

        var existingByPath = await sampleRepository.GetBySourceFilePathAsync(fullPath, cancellationToken);
        if (existingByPath is not null)
        {
            return false;
        }

        var tags = BuildFileTags(fullPath, defaultTags);

        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            64 * 1024,
            useAsync: true);

        var result = await ingestionService.IngestAsync(
            new SampleIngestionRequest(
                Content: stream,
                FileName: Path.GetFileName(fullPath),
                Tags: tags,
                SourceType: SampleSourceType.FolderScanner,
                SourceFilePath: fullPath,
                WatchedFolderId: folderId),
            cancellationToken);

        return !result.IsDuplicate;
    }

    private async Task<FolderScanSummary> ScanFolderInternalAsync(
        WatchedFolder folder,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        if (!Directory.Exists(folder.Path))
        {
            var err = $"Directory does not exist: '{folder.Path}'.";
            folder.LastScannedAtUtc = now;
            folder.LastScanFilesFound = 0;
            folder.LastScanFilesImported = 0;
            folder.LastScanError = err;
            await watchedFolderRepository.UpdateAsync(folder, cancellationToken);

            logger.LogWarning("Skipping watched folder '{Name}': {Error}", folder.Name, err);
            return new FolderScanSummary(folder.Id, folder.Path, 0, 0, 0, 1, err);
        }

        var searchOption = folder.IncludeSubdirectories
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;

        var discoveredFiles = Directory
            .EnumerateFiles(folder.Path, "*", new EnumerationOptions
            {
                RecurseSubdirectories = searchOption == SearchOption.AllDirectories,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
            })
            .Where(IsSupportedAudioFile)
            .ToList();

        var imported = 0;
        var duplicates = 0;
        var errors = 0;

        foreach (var filePath in discoveredFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var fullPath = Path.GetFullPath(filePath);
                var existingByPath = await sampleRepository.GetBySourceFilePathAsync(fullPath, cancellationToken);
                if (existingByPath is not null)
                {
                    duplicates++;
                    continue;
                }

                if (!await WaitForFileStabilityAsync(fullPath, cancellationToken))
                {
                    continue;
                }

                await using var stream = new FileStream(
                    fullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    64 * 1024,
                    useAsync: true);

                var tags = BuildFileTags(fullPath, folder.DefaultTags);
                var result = await ingestionService.IngestAsync(
                    new SampleIngestionRequest(
                        Content: stream,
                        FileName: Path.GetFileName(fullPath),
                        Tags: tags,
                        SourceType: SampleSourceType.FolderScanner,
                        SourceFilePath: fullPath,
                        WatchedFolderId: folder.Id),
                    cancellationToken);

                if (result.IsDuplicate)
                {
                    duplicates++;
                }
                else
                {
                    imported++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors++;
                logger.LogWarning(ex, "Failed to import audio file '{FilePath}' from folder '{FolderName}'.", filePath, folder.Name);
            }
        }

        folder.LastScannedAtUtc = now;
        folder.LastScanFilesFound = discoveredFiles.Count;
        folder.LastScanFilesImported = imported;
        folder.LastScanError = errors > 0 ? $"{errors} file(s) failed to import." : null;
        await watchedFolderRepository.UpdateAsync(folder, cancellationToken);

        logger.LogInformation(
            "Scanned watched folder '{Name}' ('{Path}'): found {Found}, imported {Imported}, skipped {Skipped}, errors {Errors}.",
            folder.Name,
            folder.Path,
            discoveredFiles.Count,
            imported,
            duplicates,
            errors);

        return new FolderScanSummary(
            folder.Id,
            folder.Path,
            discoveredFiles.Count,
            imported,
            duplicates,
            errors,
            folder.LastScanError);
    }

    private bool IsSupportedAudioFile(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (string.IsNullOrWhiteSpace(ext))
        {
            return false;
        }

        return options.Value.SupportedExtensions.Any(e =>
            string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> WaitForFileStabilityAsync(string filePath, CancellationToken cancellationToken)
    {
        var delayMs = Math.Max(0, options.Value.FileStabilityCheckDelayMs);
        try
        {
            var info1 = new FileInfo(filePath);
            if (!info1.Exists || info1.Length == 0)
            {
                return false;
            }

            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
                info1.Refresh();
                var info2 = new FileInfo(filePath);
                if (!info2.Exists || info2.Length != info1.Length)
                {
                    return false;
                }
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string[] BuildFileTags(string fullPath, string[] defaultTags)
    {
        var tags = new List<string>(defaultTags);
        var parentDir = Path.GetFileName(Path.GetDirectoryName(fullPath));
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            tags.Add(parentDir);
        }

        return AudioContentTypes.NormalizeTags(tags);
    }

    public static string NormalizeFolderPath(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
