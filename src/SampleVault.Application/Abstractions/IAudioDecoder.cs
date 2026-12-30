using SampleVault.Application.Models;

namespace SampleVault.Application.Abstractions;

public interface IAudioDecoder
{
    Task<DecodedAudio> DecodeAsync(
        Stream audioStream,
        string extension,
        int targetSampleRate,
        CancellationToken cancellationToken = default);
}
