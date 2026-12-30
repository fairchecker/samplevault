namespace SampleVault.Application.Utilities;

public static class AudioContentTypes
{
    private static readonly Dictionary<string, string> MimeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".wav"] = "audio/wav",
        [".wave"] = "audio/wav",
        [".mp3"] = "audio/mpeg",
        [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/opus",
        [".aiff"] = "audio/aiff",
        [".aif"] = "audio/aiff",
        [".m4a"] = "audio/mp4",
        [".mp4"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".wma"] = "audio/x-ms-wma"
    };

    public static string NormalizeExtension(string fileNameOrExtension)
    {
        var ext = Path.GetExtension(fileNameOrExtension);
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = fileNameOrExtension.StartsWith('.') ? fileNameOrExtension : "." + fileNameOrExtension;
        }

        return ext.Trim().ToLowerInvariant();
    }

    public static string ResolveContentType(string extension, string? providedContentType = null)
    {
        if (!string.IsNullOrWhiteSpace(providedContentType) &&
            !string.Equals(providedContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return providedContentType.Trim();
        }

        var normalized = NormalizeExtension(extension);
        return MimeMap.TryGetValue(normalized, out var mime) ? mime : "application/octet-stream";
    }

    public static string[] NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        return tags
            .Where(static t => !string.IsNullOrWhiteSpace(t))
            .Select(static t => t.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static t => t, StringComparer.Ordinal)
            .ToArray();
    }
}
