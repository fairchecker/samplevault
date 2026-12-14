namespace SampleVault.Application.Options;

public sealed class AudioProcessingOptions
{
    public const string SectionName = "AudioProcessing";

    public bool Enabled { get; set; } = true;
    public int MaxDegreeOfParallelism { get; set; } = Math.Max(2, Environment.ProcessorCount);
    public int WaveformBuckets { get; set; } = 256;
    public int AnalysisSampleRate { get; set; } = 44100;
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
    public bool PreferBuiltInWavDecoder { get; set; } = true;
    public int JobLeaseTimeoutSeconds { get; set; } = 300;
    public int PollIntervalSeconds { get; set; } = 5;
    public int MaxRetryAttempts { get; set; } = 3;
    public long MaxUploadSizeBytes { get; set; } = 256L * 1024 * 1024;
    public int DecodeTimeoutSeconds { get; set; } = 120;
}
