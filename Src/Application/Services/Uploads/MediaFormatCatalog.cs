using System.Collections.Frozen;

namespace FileManager.Application.Services.Uploads;

internal static class MediaFormatCatalog
{
    public static IReadOnlyDictionary<string, string> Extensions { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
        [".tif"] = "image/tiff",
        [".tiff"] = "image/tiff",
        [".avif"] = "image/avif",
        [".heic"] = "image/heic",
        [".mp4"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".mkv"] = "video/x-matroska",
        [".webm"] = "video/webm",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".flac"] = "audio/flac",
        [".pdf"] = "application/pdf"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    internal static bool IsKnown(string type) => type == "application/octet-stream" || Extensions.Values.Contains(type);

    internal static bool Matches(string mediaType, ReadOnlySpan<byte> prefix) => mediaType switch
    {
        "application/octet-stream" => true,
        "application/pdf" => prefix.StartsWith("%PDF-"u8),
        "image/png" => prefix.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/jpeg" => prefix.StartsWith(new byte[] { 255, 216, 255 }),
        "image/gif" => prefix.StartsWith("GIF87a"u8) || prefix.StartsWith("GIF89a"u8),
        "image/webp" => Riff(prefix, "WEBP"u8),
        "image/bmp" => prefix.StartsWith("BM"u8),
        "image/tiff" => prefix.StartsWith("II*\0"u8) || prefix.StartsWith("MM\0*"u8),
        "image/avif" => Brand(prefix, "avif"u8) || Brand(prefix, "avis"u8),
        "image/heic" => Brand(prefix, "heic"u8) || Brand(prefix, "heix"u8) || Brand(prefix, "hevc"u8),
        "video/quicktime" => Brand(prefix, "qt  "u8),
        "video/mp4" => Brand(prefix, "isom"u8) || Brand(prefix, "iso2"u8) || Brand(prefix, "mp41"u8) ||
            Brand(prefix, "mp42"u8) || Brand(prefix, "avc1"u8) || Brand(prefix, "iso5"u8) ||
            Brand(prefix, "iso6"u8) || Brand(prefix, "dash"u8),
        "video/x-matroska" => Ebml(prefix, "matroska"u8),
        "video/webm" => Ebml(prefix, "webm"u8),
        "audio/mpeg" => prefix.StartsWith("ID3"u8) ||
            (prefix.Length >= 3 && prefix[0] == 255 && (prefix[1] & 0xE0) == 0xE0 && (prefix[1] & 0x06) != 0),
        "audio/wav" => Riff(prefix, "WAVE"u8),
        "audio/flac" => prefix.StartsWith("fLaC"u8),
        _ => false
    };

    private static bool Brand(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> brand) =>
        prefix.Length >= 12 && prefix[4..8].SequenceEqual("ftyp"u8) && prefix[8..12].SequenceEqual(brand);
    private static bool Riff(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> type) =>
        prefix.Length >= 12 && prefix[..4].SequenceEqual("RIFF"u8) && prefix[8..12].SequenceEqual(type);
    private static bool Ebml(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> type) =>
        prefix.StartsWith(new byte[] { 26, 69, 223, 163 }) && prefix.IndexOf(type) > 0;
}