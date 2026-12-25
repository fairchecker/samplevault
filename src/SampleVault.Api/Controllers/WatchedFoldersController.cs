using Microsoft.AspNetCore.Mvc;
using SampleVault.Api.Contracts;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Models;
using SampleVault.Application.Utilities;
using SampleVault.Domain.Entities;
using SampleVault.Infrastructure.Workers;

namespace SampleVault.Api.Controllers;

[ApiController]
[Route("api/v1/watched-folders")]
[Produces("application/json")]
public sealed class WatchedFoldersController(
    IWatchedFolderRepository watchedFolderRepository,
    IFolderScannerService folderScannerService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WatchedFolderResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WatchedFolderResponse>>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var folders = await watchedFolderRepository.GetAllAsync(cancellationToken);
        return Ok(folders.Select(WatchedFolderResponse.FromEntity).ToList());
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WatchedFolderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WatchedFolderResponse>> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var folder = await watchedFolderRepository.GetByIdAsync(id, cancellationToken);
        return folder is null ? NotFound() : Ok(WatchedFolderResponse.FromEntity(folder));
    }

    [HttpPost]
    [ProducesResponseType(typeof(WatchedFolderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WatchedFolderResponse>> CreateAsync(
        [FromBody] CreateWatchedFolderRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedPath = FolderScannerService.NormalizeFolderPath(request.Path);
        var existing = await watchedFolderRepository.GetByPathAsync(normalizedPath, cancellationToken);
        if (existing is not null)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Watched folder already exists",
                Detail = $"Folder '{normalizedPath}' is already registered under ID '{existing.Id}'."
            });
        }

        var folder = new WatchedFolder
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Path = normalizedPath,
            IncludeSubdirectories = request.IncludeSubdirectories,
            IsEnabled = request.IsEnabled,
            DefaultTags = AudioContentTypes.NormalizeTags(request.DefaultTags),
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        await watchedFolderRepository.AddAsync(folder, cancellationToken);

        if (request.ScanImmediately && folder.IsEnabled)
        {
            await folderScannerService.ScanFolderAsync(folder.Id, cancellationToken);
            folder = await watchedFolderRepository.GetByIdAsync(folder.Id, cancellationToken) ?? folder;
        }

        return Created($"/api/v1/watched-folders/{folder.Id}", WatchedFolderResponse.FromEntity(folder));
    }

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(WatchedFolderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WatchedFolderResponse>> UpdateAsync(
        Guid id,
        [FromBody] UpdateWatchedFolderRequest request,
        CancellationToken cancellationToken = default)
    {
        var folder = await watchedFolderRepository.GetByIdAsync(id, cancellationToken);
        if (folder is null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            folder.Name = request.Name.Trim();
        }

        if (request.IncludeSubdirectories.HasValue)
        {
            folder.IncludeSubdirectories = request.IncludeSubdirectories.Value;
        }

        if (request.IsEnabled.HasValue)
        {
            folder.IsEnabled = request.IsEnabled.Value;
        }

        if (request.DefaultTags is not null)
        {
            folder.DefaultTags = AudioContentTypes.NormalizeTags(request.DefaultTags);
        }

        await watchedFolderRepository.UpdateAsync(folder, cancellationToken);
        return Ok(WatchedFolderResponse.FromEntity(folder));
    }

    [HttpPost("{id:guid}/scan")]
    [ProducesResponseType(typeof(FolderScanSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FolderScanSummary>> TriggerScanAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var summary = await folderScannerService.ScanFolderAsync(id, cancellationToken);
        return Ok(summary);
    }

    [HttpPost("scan-all")]
    [ProducesResponseType(typeof(IReadOnlyList<FolderScanSummary>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FolderScanSummary>>> TriggerScanAllAsync(
        CancellationToken cancellationToken = default)
    {
        var summaries = await folderScannerService.ScanAllEnabledFoldersAsync(cancellationToken);
        return Ok(summaries);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await watchedFolderRepository.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }
}
