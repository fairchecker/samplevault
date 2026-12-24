using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Workers;

/// <summary>
/// Parallel background worker pool that continuously claims pending audio analysis jobs from PostgreSQL
/// (<c>FOR UPDATE SKIP LOCKED</c>) and computes waveform, BPM, and musical key concurrently across N workers.
/// </summary>
public sealed class SampleProcessingWorker(
    IServiceScopeFactory scopeFactory,
    IProcessingQueue processingQueue,
    IOptions<AudioProcessingOptions> options,
    ILogger<SampleProcessingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if (!opts.Enabled)
        {
            logger.LogInformation("SampleProcessingWorker is disabled via configuration.");
            return;
        }

        var concurrency = Math.Clamp(opts.MaxDegreeOfParallelism, 1, 32);
        logger.LogInformation(
            "Starting SampleProcessingWorker with {Concurrency} parallel worker loops.",
            concurrency);

        var workers = Enumerable.Range(1, concurrency)
            .Select(slot => RunWorkerLoopAsync(slot, opts, stoppingToken))
            .ToArray();

        await Task.WhenAll(workers);
    }

    private async Task RunWorkerLoopAsync(
        int slot,
        AudioProcessingOptions opts,
        CancellationToken stoppingToken)
    {
        var workerId = $"{Environment.MachineName}:worker-{slot}";
        var leaseDuration = TimeSpan.FromSeconds(Math.Max(30, opts.JobLeaseTimeoutSeconds));
        var pollInterval = TimeSpan.FromSeconds(Math.Max(1, opts.PollIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            SampleProcessingJob? job = null;
            try
            {
                job = await processingQueue.ClaimNextJobAsync(workerId, leaseDuration, stoppingToken);
                if (job is null)
                {
                    await processingQueue.WaitForWorkAsync(pollInterval, stoppingToken);
                    continue;
                }

                await ProcessJobAsync(job, workerId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "[{WorkerId}] Error while claiming/processing job {JobId} (Sample {SampleId}).",
                    workerId,
                    job?.Id,
                    job?.SampleId);

                if (job is not null)
                {
                    try
                    {
                        await processingQueue.MarkFailedOrRetryAsync(job.Id, ex.Message, CancellationToken.None);

                        if (job.AttemptCount >= job.MaxAttempts)
                        {
                            using var scope = scopeFactory.CreateScope();
                            var repo = scope.ServiceProvider.GetRequiredService<ISampleRepository>();
                            await repo.MarkProcessingFailedAsync(job.SampleId, ex.Message, CancellationToken.None);
                        }
                    }
                    catch (Exception markEx)
                    {
                        logger.LogError(markEx, "[{WorkerId}] Failed to record error state for job {JobId}.", workerId, job.Id);
                    }
                }
                else
                {
                    // Back off briefly if database is momentarily unreachable
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
            }
        }
    }

    private async Task ProcessJobAsync(
        SampleProcessingJob job,
        string workerId,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        using var scope = scopeFactory.CreateScope();
        var downloadService = scope.ServiceProvider.GetRequiredService<ISampleDownloadService>();
        var analysisPipeline = scope.ServiceProvider.GetRequiredService<IAudioAnalysisPipeline>();
        var sampleRepository = scope.ServiceProvider.GetRequiredService<ISampleRepository>();

        var opened = await downloadService.OpenDecompressedStreamAsync(job.SampleId, cancellationToken);
        if (opened is null)
        {
            logger.LogWarning("[{WorkerId}] Sample {SampleId} no longer exists; completing job {JobId}.", workerId, job.SampleId, job.Id);
            await processingQueue.MarkCompletedAsync(job.Id, cancellationToken);
            return;
        }

        var (descriptor, decompressedStream) = opened.Value;
        await using (decompressedStream)
        {
            var extension = Path.GetExtension(descriptor.FileName);
            var analysis = await analysisPipeline.AnalyzeAsync(decompressedStream, extension, cancellationToken);
            await sampleRepository.SaveAnalysisResultAsync(job.SampleId, analysis, cancellationToken);
            await processingQueue.MarkCompletedAsync(job.Id, cancellationToken);

            sw.Stop();
            logger.LogInformation(
                "[{WorkerId}] Processed sample {SampleId} ('{FileName}') in {ElapsedMs} ms — Duration: {Duration:F2}s, BPM: {Bpm}, Key: {Key} ({Camelot}).",
                workerId,
                job.SampleId,
                descriptor.FileName,
                sw.ElapsedMilliseconds,
                analysis.Metadata.DurationSeconds,
                analysis.Bpm?.Bpm,
                analysis.Key?.Notation ?? "N/A",
                analysis.Key?.CamelotCode ?? "N/A");
        }
    }
}
