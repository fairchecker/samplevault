using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using SampleVault.Api.Contracts;
using SampleVault.Application.Abstractions;
using SampleVault.Domain.Enums;

namespace SampleVault.Api.Controllers;

/// <summary>
/// High-throughput external download and streaming API with streaming LZ4/Zstd decompression,
/// ETag caching (304), HTTP byte-range support (206), waveform data, and on-the-fly ZIP packs.
/// </summary>
[ApiController]
[Route("api/v1/samples")]
public sealed class DownloadController(
    ISampleDownloadService downloadService,
    ISampleRepository sampleRepository) : ControllerBase
{
    private const int StreamBufferSize = 64 * 1024;

    /// <summary>
    /// Downloads a sample as an attachment, decompressing directly from PostgreSQL on the fly.
    /// Supports ETag / If-None-Match and HTTP Range requests.
    /// </summary>
    [HttpGet("{id:guid}/download")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status416RangeNotSatisfiable)]
    public Task<IActionResult> DownloadAsync(Guid id, CancellationToken cancellationToken = default) =>
        ServeSampleAudioAsync(id, inline: false, cancellationToken);

    /// <summary>
    /// Streams a sample inline for browser/DAW playback with full HTTP Range seeking support.
    /// </summary>
    [HttpGet("{id:guid}/stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status416RangeNotSatisfiable)]
    public Task<IActionResult> StreamAsync(Guid id, CancellationToken cancellationToken = default) =>
        ServeSampleAudioAsync(id, inline: true, cancellationToken);

    /// <summary>
    /// Returns the precomputed peak and RMS waveform data for rendering interactive audio timelines.
    /// </summary>
    [HttpGet("{id:guid}/waveform")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(WaveformResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetWaveformAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var waveform = await sampleRepository.GetWaveformAsync(id, cancellationToken);
        if (waveform is not null)
        {
            return Ok(WaveformResponse.FromEntity(waveform));
        }

        var sample = await sampleRepository.GetByIdAsync(id, includeWaveform: false, cancellationToken);
        if (sample is null)
        {
            return NotFound();
        }

        if (sample.ProcessingStatus is ProcessingStatus.Pending or ProcessingStatus.Processing)
        {
            return Accepted(new
            {
                sampleId = id,
                status = sample.ProcessingStatus.ToString(),
                message = "Waveform is currently being generated."
            });
        }

        return NotFound(new ProblemDetails
        {
            Title = "Waveform unavailable",
            Detail = sample.ProcessingError ?? "Waveform generation did not complete for this sample."
        });
    }

    /// <summary>
    /// Streams multiple requested samples as an uncompressed ZIP pack for external bulk downloads.
    /// </summary>
    [HttpPost("download/batch")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> DownloadBatchAsync(
        [FromBody] BatchDownloadRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.SampleIds is null || request.SampleIds.Length == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Empty batch request",
                Detail = "At least one sampleId is required."
            });
        }

        var archiveName = $"samplevault-pack-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.zip";
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "application/zip";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
        {
            FileNameStar = archiveName,
            FileName = archiveName
        }.ToString();

        await downloadService.WriteBatchZipAsync(request.SampleIds, Response.Body, cancellationToken);
        return new EmptyResult();
    }

    private async Task<IActionResult> ServeSampleAudioAsync(
        Guid sampleId,
        bool inline,
        CancellationToken cancellationToken)
    {
        var descriptor = await downloadService.GetDescriptorAsync(sampleId, cancellationToken);
        if (descriptor is null)
        {
            return NotFound();
        }

        var etag = new EntityTagHeaderValue($"\"{descriptor.Sha256Hash}\"");
        Response.Headers.ETag = etag.ToString();
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers["X-SampleVault-Compression"] = descriptor.CompressionAlgorithm.ToString();
        Response.Headers["X-SampleVault-Original-Size"] = descriptor.OriginalSizeBytes.ToString();
        Response.Headers["X-SampleVault-Compressed-Size"] = descriptor.CompressedSizeBytes.ToString();

        var ifNoneMatch = Request.GetTypedHeaders().IfNoneMatch;
        if (ifNoneMatch is { Count: > 0 } && ifNoneMatch.Any(tag => tag.Equals(etag)))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(descriptor.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();

        var totalLength = descriptor.OriginalSizeBytes;
        var rangeHeader = Request.GetTypedHeaders().Range;

        if (rangeHeader is not null &&
            string.Equals(rangeHeader.Unit.Value, "bytes", StringComparison.OrdinalIgnoreCase) &&
            rangeHeader.Ranges.Count == 1)
        {
            var range = rangeHeader.Ranges.First();
            long start;
            long end;

            if (range.From.HasValue)
            {
                start = range.From.Value;
                end = range.To.HasValue ? Math.Min(range.To.Value, totalLength - 1) : totalLength - 1;
            }
            else if (range.To.HasValue)
            {
                var suffixLength = range.To.Value;
                start = Math.Max(0, totalLength - suffixLength);
                end = totalLength - 1;
            }
            else
            {
                start = 0;
                end = totalLength - 1;
            }

            if (totalLength == 0 || start < 0 || start >= totalLength || end < start)
            {
                Response.Headers.ContentRange = $"bytes */{totalLength}";
                return StatusCode(StatusCodes.Status416RangeNotSatisfiable);
            }

            var length = end - start + 1;
            Response.StatusCode = StatusCodes.Status206PartialContent;
            Response.ContentType = descriptor.ContentType;
            Response.ContentLength = length;
            Response.Headers.ContentRange = $"bytes {start}-{end}/{totalLength}";

            await downloadService.StreamDecompressedRangeAsync(sampleId, Response.Body, start, length, cancellationToken);
            return new EmptyResult();
        }

        var opened = await downloadService.OpenDecompressedStreamAsync(sampleId, cancellationToken);
        if (opened is null)
        {
            return NotFound();
        }

        await using var decompressedStream = opened.Value.DecompressedStream;
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = descriptor.ContentType;
        Response.ContentLength = totalLength;

        await decompressedStream.CopyToAsync(Response.Body, StreamBufferSize, cancellationToken);
        return new EmptyResult();
    }
}
