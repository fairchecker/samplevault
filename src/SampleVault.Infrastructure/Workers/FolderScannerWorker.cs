using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Workers;

/// <summary>
/// Background worker that monitors configured and database-registered directories for audio samples
/// using periodic scans combined with debounced real-time <see cref="FileSystemWatcher"/> events.
/// </summary>
public sealed class FolderScannerWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<FolderScannerOptions> options,
    ILogger<FolderScannerWorker> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pendingDebounces = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if (!opts.Enabled)
        {
            logger.LogInformation("FolderScannerWorker is disabled via configuration.");
            return;
        }

        logger.LogInformation(
            "Starting FolderScannerWorker (poll interval: {Interval}s, real-time watcher: {WatcherEnabled}).",
            opts.PollIntervalSeconds,
            opts.EnableFileSystemWatcher);

        try
        {
            await InitializeAndScanOnceAsync(opts, stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, opts.PollIntervalSeconds)));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SyncWatchersAndScanAsync(opts, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
        finally
        {
            DisposeWatchers();
        }
    }

    private async Task InitializeAndScanOnceAsync(FolderScannerOptions opts, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var scanner = scope.ServiceProvider.GetRequiredService<IFolderScannerService>();
            await scanner.EnsureSeedFoldersAsync(stoppingToken);
            await SyncWatchersAndScanAsync(opts, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Initial folder scan encountered an error; will retry on next poll cycle.");
        }
    }

    private async Task SyncWatchersAndScanAsync(FolderScannerOptions opts, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var folderRepo = scope.ServiceProvider.GetRequiredService<IWatchedFolderRepository>();
            var scanner = scope.ServiceProvider.GetRequiredService<IFolderScannerService>();

            var enabledFolders = await folderRepo.GetEnabledAsync(stoppingToken);

            if (opts.EnableFileSystemWatcher)
            {
                SynchronizeFileSystemWatchers(enabledFolders, opts, stoppingToken);
            }

            await scanner.ScanAllEnabledFoldersAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Periodic folder scan cycle failed.");
        }
    }

    private void SynchronizeFileSystemWatchers(
        IReadOnlyList<WatchedFolder> enabledFolders,
        FolderScannerOptions opts,
        CancellationToken stoppingToken)
    {
        var activeIds = enabledFolders.Select(f => f.Id).ToHashSet();

        foreach (var staleId in _watchers.Keys.Where(id => !activeIds.Contains(id)).ToList())
        {
            if (_watchers.TryRemove(staleId, out var watcher))
            {
                watcher.Dispose();
            }
        }

        foreach (var folder in enabledFolders)
        {
            if (_watchers.ContainsKey(folder.Id) || !Directory.Exists(folder.Path))
            {
                continue;
            }

            try
            {
                var watcher = new FileSystemWatcher(folder.Path)
                {
                    IncludeSubdirectories = folder.IncludeSubdirectories,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };

                void ScheduleImport(string path) => DebounceImport(folder.Id, path, folder.DefaultTags, opts, stoppingToken);

                watcher.Created += (_, e) => ScheduleImport(e.FullPath);
                watcher.Renamed += (_, e) => ScheduleImport(e.FullPath);
                watcher.Error += (_, e) => logger.LogWarning(e.GetException(), "FileSystemWatcher error on '{Path}'.", folder.Path);

                if (!_watchers.TryAdd(folder.Id, watcher))
                {
                    watcher.Dispose();
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not attach FileSystemWatcher to '{Path}'; falling back to periodic polling.", folder.Path);
            }
        }
    }

    private void DebounceImport(
        Guid folderId,
        string filePath,
        string[] defaultTags,
        FolderScannerOptions opts,
        CancellationToken stoppingToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var previous = _pendingDebounces.AddOrUpdate(filePath, cts, (_, old) =>
        {
            old.Cancel();
            old.Dispose();
            return cts;
        });

        if (!ReferenceEquals(previous, cts))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Math.Max(100, opts.DebounceMilliseconds), cts.Token);
                using var scope = scopeFactory.CreateScope();
                var scanner = scope.ServiceProvider.GetRequiredService<IFolderScannerService>();
                await scanner.TryImportSingleFileAsync(folderId, filePath, defaultTags, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Replaced by newer event or shutting down
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Real-time folder import failed for '{FilePath}'.", filePath);
            }
            finally
            {
                _pendingDebounces.TryRemove(new KeyValuePair<string, CancellationTokenSource>(filePath, cts));
                cts.Dispose();
            }
        }, CancellationToken.None);
    }

    private void DisposeWatchers()
    {
        foreach (var (_, watcher) in _watchers)
        {
            watcher.Dispose();
        }
        _watchers.Clear();

        foreach (var (_, cts) in _pendingDebounces)
        {
            cts.Cancel();
            cts.Dispose();
        }
        _pendingDebounces.Clear();
    }
}
