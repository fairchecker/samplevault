using SampleVault.Domain.ValueObjects;

namespace SampleVault.Application.Models;

public sealed record AudioAnalysisResult(
    AudioMetadata Metadata,
    WaveformData Waveform,
    BpmEstimate? Bpm,
    MusicalKey? Key);
