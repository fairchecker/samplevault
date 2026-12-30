namespace SampleVault.Application.Models;

public sealed record AudioMetadata(
    double DurationSeconds,
    int SampleRate,
    int Channels,
    int? BitDepth,
    string? AudioCodec);
