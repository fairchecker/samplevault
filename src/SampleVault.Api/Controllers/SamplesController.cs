using Microsoft.AspNetCore.Mvc;
using SampleVault.Api.Contracts;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Utilities;
using SampleVault.Domain.Enums;

namespace SampleVault.Api.Controllers;

[ApiController]
[Route("api/v1/samples")]
[Produces("application/json")]
public sealed class SamplesController(
    ISampleRepository sampleRepository,
    ISampleIngestionService ingestionService,
    IProcessingQueue processingQueue) : ControllerBase
{
    /// <summary>
    /// Searches and filters samples by name, tags, BPM range, musical/Camelot key, format, duration, and status.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<SampleResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<SampleResponse>>> ListAsync(
        [FromQuery] string? search,
        [FromQuery] string[]? tags,
        [FromQuery] double? minBpm,
        [FromQuery] double? maxBpm,
        [FromQuery] string? musicalKey,
        [FromQuery] string? camelotKey,
        [FromQuery] string? extension,
        [FromQuery] ProcessingStatus? status,
        [FromQuery] Guid? watchedFolderId,
        [FromQuery] bool? isLoop,
        [FromQuery] double? minDurationSeconds,
        [FromQuery] double? maxDurationSeconds,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] bool sortDescending = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var filter = new SampleQueryFilter
        {
            Search = search,
            Tags = tags,
            MinBpm = minBpm,
            MaxBpm = maxBpm,
            MusicalKey = musicalKey,
            CamelotKey = camelotKey,
            Extension = extension,
            Status = status,
            WatchedFolderId = watchedFolderId,
            IsLoop = isLoop,
            MinDurationSeconds = minDurationSeconds,
            MaxDurationSeconds = maxDurationSeconds,
            SortBy = sortBy,
            SortDescending = sortDescending,
            Page = page,
            PageSize = pageSize
        };

        var result = await sampleRepository.QueryAsync(filter, cancellationToken);
        var mapped = result.Items.Select(s => SampleResponse.FromEntity(s)).ToList();

        return Ok(new PagedResult<SampleResponse>(mapped, result.Page, result.PageSize, result.TotalCount));
    }

    /// <summary>
    /// Retrieves full metadata (and optional waveform) for a single sample.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SampleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SampleResponse>> GetByIdAsync(
        Guid id,
        [FromQuery] bool includeWaveform = false,
        CancellationToken cancellationToken = default)
    {
        var sample = await sampleRepository.GetByIdAsync(id, includeWaveform, cancellationToken);
        if (sample is null)
        {
            return NotFound();
        }

        return Ok(SampleResponse.FromEntity(sample, includeWaveform));
    }

    /// <summary>
    /// Uploads an audio sample, compresses it into PostgreSQL (LZ4/Zstd), and enqueues parallel DSP analysis.
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(268_435_456)]
    [RequestFormLimits(MultipartBodyLengthLimit = 268_435_456)]
    [ProducesResponseType(typeof(SampleResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(SampleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SampleResponse>> UploadAsync(
        IFormFile file,
        [FromForm] string? name,
        [FromForm] string[]? tags,
        [FromForm] CompressionAlgorithm? compressionAlgorithm,
        CancellationToken cancellationToken = default)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid upload",
                Detail = "An audio file must be provided."
            });
        }

        await using var stream = file.OpenReadStream();
        var ingestion = await ingestionService.IngestAsync(
            new SampleIngestionRequest(
                Content: stream,
                FileName: file.FileName,
                DisplayName: name,
                ContentType: file.ContentType,
                Tags: SplitCommaTags(tags),
                SourceType: SampleSourceType.ApiUpload,
                PreferredAlgorithm: compressionAlgorithm),
            cancellationToken);

        var dto = SampleResponse.FromEntity(ingestion.Sample);

        if (ingestion.IsDuplicate)
        {
            Response.Headers["X-SampleVault-Duplicate"] = "true";
            return Ok(dto);
        }

        return Created($"/api/v1/samples/{dto.Id}", dto);
    }

    /// <summary>
    /// Uploads multiple audio samples in a single multipart request.
    /// </summary>
    [HttpPost("batch")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(536_870_912)]
    [RequestFormLimits(MultipartBodyLengthLimit = 536_870_912)]
    [ProducesResponseType(typeof(BatchUploadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<BatchUploadResponse>> UploadBatchAsync(
        List<IFormFile> files,
        [FromForm] string[]? tags,
        [FromForm] CompressionAlgorithm? compressionAlgorithm,
        CancellationToken cancellationToken = default)
    {
        if (files is null || files.Count == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid batch upload",
                Detail = "At least one audio file must be provided."
            });
        }

        var parsedTags = SplitCommaTags(tags);
        var items = new List<BatchUploadItemResult>(files.Count);
        var uploaded = 0;
        var duplicates = 0;
        var failed = 0;

        foreach (var file in files)
        {
            try
            {
                await using var stream = file.OpenReadStream();
                var result = await ingestionService.IngestAsync(
                    new SampleIngestionRequest(
                        Content: stream,
                        FileName: file.FileName,
                        ContentType: file.ContentType,
                        Tags: parsedTags,
                        SourceType: SampleSourceType.ApiUpload,
                        PreferredAlgorithm: compressionAlgorithm),
                    cancellationToken);

                if (result.IsDuplicate)
                {
                    duplicates++;
                }
                else
                {
                    uploaded++;
                }

                items.Add(new BatchUploadItemResult(
                    file.FileName,
                    result.IsDuplicate,
                    SampleResponse.FromEntity(result.Sample),
                    null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                items.Add(new BatchUploadItemResult(file.FileName, false, null, ex.Message));
            }
        }

        return Ok(new BatchUploadResponse(files.Count, uploaded, duplicates, failed, items));
    }

    /// <summary>
    /// Updates display name and/or tags of an existing sample.
    /// </summary>
    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(SampleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SampleResponse>> UpdateAsync(
        Guid id,
        [FromBody] UpdateSampleRequest request,
        CancellationToken cancellationToken = default)
    {
        var sample = await sampleRepository.GetByIdAsync(id, includeWaveform: false, cancellationToken);
        if (sample is null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            sample.Name = request.Name.Trim();
        }

        if (request.Tags is not null)
        {
            sample.Tags = AudioContentTypes.NormalizeTags(request.Tags);
        }

        await sampleRepository.UpdateAsync(sample, cancellationToken);
        return Ok(SampleResponse.FromEntity(sample));
    }

    /// <summary>
    /// Re-enqueues a sample for background waveform, BPM, and key analysis.
    /// </summary>
    [HttpPost("{id:guid}/reprocess")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReprocessAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var enqueued = await processingQueue.EnqueueReprocessAsync(id, cancellationToken);
        if (!enqueued)
        {
            return NotFound();
        }

        return Accepted(new { sampleId = id, status = ProcessingStatus.Pending.ToString() });
    }

    /// <summary>
    /// Permanently deletes a sample along with its compressed audio blob, waveform, and processing job.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await sampleRepository.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    private static string[] SplitCommaTags(string[]? rawTags)
    {
        if (rawTags is null || rawTags.Length == 0)
        {
            return [];
        }

        return rawTags
            .SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToArray();
    }
}
