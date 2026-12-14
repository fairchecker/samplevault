using SampleVault.Domain.Entities;
using SampleVault.Domain.Enums;

namespace SampleVault.Application.Models;

public sealed record SampleIngestionRequest(
    Stream Content,
    string FileName,
    string? DisplayName = null,
    string? ContentType = null,
    string[]? Tags = null,
    SampleSourceType SourceType = SampleSourceType.ApiUpload,
    string? SourceFilePath = null,
    Guid? WatchedFolderId = null,
    CompressionAlgorithm? PreferredAlgorithm = null);

public sealed record SampleIngestionResult(
    Sample Sample,
    bool IsDuplicate);
