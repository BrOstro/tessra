using System.Text.Unicode;

namespace Tessra.Api.Files;

/// <summary>
/// Server-side type detection from magic bytes (plus extension for text) and the serving policy
/// that decides what may render inline on the application origin.
/// </summary>
public static class ContentTypes
{
    public const string OctetStream = "application/octet-stream";
    public const string PlainText = "text/plain; charset=utf-8";

    /// <summary>Types that can carry script or markup and must never render inline.</summary>
    private static readonly HashSet<string> ActiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".xhtml", ".xht", ".shtml", ".svg", ".svgz", ".xml", ".xsl", ".xslt", ".mht", ".mhtml",
    };

    /// <summary>Passive types allowed to render inline. PDF is excluded until verified under CSP sandbox.</summary>
    private static readonly HashSet<string> InlineAllowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/webp", "image/avif",
        "video/mp4", "video/webm", "audio/mpeg", "audio/ogg", "audio/wav", "audio/flac", "audio/mp4",
        PlainText,
    };

    public static string Detect(ReadOnlySpan<byte> prefix, string fileName)
    {
        if (prefix.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return "image/png";
        if (prefix.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (prefix.StartsWith("GIF87a"u8) || prefix.StartsWith("GIF89a"u8)) return "image/gif";
        if (IsRiff(prefix, "WEBP"u8)) return "image/webp";
        if (IsRiff(prefix, "WAVE"u8)) return "audio/wav";
        if (prefix.StartsWith("%PDF-"u8)) return "application/pdf";
        if (prefix.StartsWith("OggS"u8)) return "audio/ogg";
        if (prefix.StartsWith("fLaC"u8)) return "audio/flac";
        if (prefix.StartsWith("ID3"u8) || (prefix.Length > 1 && prefix[0] == 0xFF && (prefix[1] & 0xE0) == 0xE0)) return "audio/mpeg";
        if (prefix.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
        {
            return Path.GetExtension(fileName).Equals(".webm", StringComparison.OrdinalIgnoreCase) ? "video/webm" : "video/x-matroska";
        }
        if (prefix.Length >= 12 && prefix[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = prefix[8..12];
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return "image/avif";
            if (brand.SequenceEqual("M4A "u8)) return "audio/mp4";
            if (brand.SequenceEqual("qt  "u8)) return "video/quicktime";
            return "video/mp4";
        }

        var extension = Path.GetExtension(fileName);
        if (ActiveExtensions.Contains(extension))
        {
            return extension.ToLowerInvariant() switch
            {
                ".svg" or ".svgz" => "image/svg+xml",
                ".xml" or ".xsl" or ".xslt" => "application/xml",
                _ => "text/html",
            };
        }
        return LooksLikeText(prefix) ? PlainText : OctetStream;
    }

    /// <summary>Returns the type and disposition to serve: allowlisted passive types inline, everything else as an opaque attachment.</summary>
    public static (string ContentType, bool Inline) ServingPolicy(string detectedType) =>
        InlineAllowlist.Contains(detectedType) ? (detectedType, true) : (detectedType == "application/pdf" ? detectedType : OctetStream, false);

    public static bool IsImage(string type) => type.StartsWith("image/", StringComparison.Ordinal) && InlineAllowlist.Contains(type);

    public static bool IsVideo(string type) => type.StartsWith("video/", StringComparison.Ordinal) && InlineAllowlist.Contains(type);

    public static bool IsAudio(string type) => type.StartsWith("audio/", StringComparison.Ordinal) && InlineAllowlist.Contains(type);

    private static bool IsRiff(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> form) =>
        prefix.Length >= 12 && prefix.StartsWith("RIFF"u8) && prefix[8..12].SequenceEqual(form);

    private static bool LooksLikeText(ReadOnlySpan<byte> prefix)
    {
        if (prefix.IsEmpty || prefix.Contains((byte)0))
        {
            return prefix.IsEmpty;
        }
        // The prefix may end mid-sequence; tolerate up to 3 trailing bytes of an incomplete character.
        for (var trim = 0; trim <= Math.Min(3, prefix.Length - 1); trim++)
        {
            if (Utf8.IsValid(prefix[..^trim]))
            {
                return true;
            }
        }
        return false;
    }
}
