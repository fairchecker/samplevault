using SampleVault.Domain.Enums;

namespace SampleVault.Domain.ValueObjects;

public sealed record MusicalKey(
    int PitchClass,
    MusicalScale Scale,
    string Notation,
    string CamelotCode,
    double Confidence)
{
    private static readonly string[] MajorNames =
    [
        "C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"
    ];

    private static readonly string[] MinorNames =
    [
        "Cm", "C#m", "Dm", "Ebm", "Em", "Fm", "F#m", "Gm", "G#m", "Am", "Bbm", "Bm"
    ];

    // Standard Camelot wheel codes indexed by pitch class (0 = C .. 11 = B)
    private static readonly string[] MajorCamelot =
    [
        "8B", "3B", "10B", "5B", "12B", "7B", "2B", "9B", "4B", "11B", "6B", "1B"
    ];

    private static readonly string[] MinorCamelot =
    [
        "5A", "12A", "7A", "2A", "9A", "4A", "11A", "6A", "1A", "8A", "3A", "10A"
    ];

    public static MusicalKey FromPitchClass(int pitchClass, MusicalScale scale, double confidence)
    {
        var normalized = ((pitchClass % 12) + 12) % 12;
        var clampedConfidence = Math.Clamp(confidence, 0.0, 1.0);

        return scale == MusicalScale.Major
            ? new MusicalKey(normalized, scale, MajorNames[normalized], MajorCamelot[normalized], clampedConfidence)
            : new MusicalKey(normalized, scale, MinorNames[normalized], MinorCamelot[normalized], clampedConfidence);
    }

    public static string NormalizeQueryKey(string rawKey)
    {
        var trimmed = rawKey.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return trimmed;
        }

        // Normalize common enharmonic equivalents for consistent lookup
        return trimmed.ToUpperInvariant() switch
        {
            "DB" => "C#",
            "D#" => "Eb",
            "GB" => "F#",
            "G#" => "Ab",
            "A#" => "Bb",
            "DBM" => "C#m",
            "D#M" => "Ebm",
            "GBM" => "F#m",
            "ABM" => "G#m",
            "A#M" => "Bbm",
            _ => trimmed
        };
    }
}
