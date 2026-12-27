using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SampleVault.Api.Contracts;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Infrastructure.Audio;

namespace SampleVault.Api.Controllers;

[ApiController]
[Route("api/v1/system")]
[Produces("application/json")]
public sealed class SystemController(
    ISampleRepository sampleRepository,
    FfmpegAudioDecoder ffmpegDecoder,
    IOptions<AudioProcessingOptions> processingOptions,
    IOptions<FolderScannerOptions> scannerOptions) : ControllerBase
{
    /// <summary>
    /// Returns library compression metrics, processing queue breakdown, active codec, and FFmpeg status.
    /// </summary>
    [HttpGet("stats")]
    [ProducesResponseType(typeof(SystemStatsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SystemStatsResponse>> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        var statsTask = sampleRepository.GetLibraryStatsAsync(cancellationToken);
        var ffmpegTask = ffmpegDecoder.IsAvailableAsync(cancellationToken);

        await Task.WhenAll(statsTask, ffmpegTask);

        return Ok(new SystemStatsResponse(
            Library: statsTask.Result,
            ProcessingParallelism: processingOptions.Value.MaxDegreeOfParallelism,
            FfmpegAvailable: ffmpegTask.Result,
            FolderScannerEnabled: scannerOptions.Value.Enabled,
            SupportedExtensions: scannerOptions.Value.SupportedExtensions));
    }
}
