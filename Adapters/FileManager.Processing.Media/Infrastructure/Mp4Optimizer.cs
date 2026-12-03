using System.Text.Json.Nodes;
using FileManager.Processing.Media.Application.Contracts;
using FileManager.Processing.Media.Common;

namespace FileManager.Processing.Media.Infrastructure;

internal sealed class Mp4Optimizer(NativeMediaOptions options)
    : NativeMediaOptimizer(options, "video/mp4", "mp4", "video/mp4", "mp4")
{
    protected override async Task<bool> CreateCandidateAsync(
        string source,
        string destination,
        string directory,
        long length,
        CancellationToken ct)
    {
        var original = await ProbeAsync(source, directory, ct);
        if (original is null)
            return false;

        var result = await NativeCommand.RunAsync(Options.FFmpeg,
            ["-nostdin", "-v", "error", "-max_alloc", Number(Options.MemoryBytes), "-protocol_whitelist", "file",
                "-f", "mov", "-enable_drefs", "0", "-i", source, "-map", "0", "-map_metadata", "0", "-map_chapters", "0",
                "-c", "copy", "-movflags", "+faststart", "-fs", Number(length), destination],
            directory, Options, ct);
        return result is not null && JsonNode.DeepEquals(original, await ProbeAsync(destination, directory, ct));
    }

    private async Task<JsonNode?> ProbeAsync(string path, string directory, CancellationToken ct)
    {
        var result = await NativeCommand.RunAsync(Options.FFprobe,
            ["-v", "error", "-max_alloc", Number(Options.MemoryBytes), "-protocol_whitelist", "file", "-f", "mov",
                "-enable_drefs", "0", "-show_format", "-show_streams", "-show_chapters", "-show_packets",
                "-show_data_hash", "sha256", "-of", "json", path], directory, Options, ct);
        if (result is null || JsonNode.Parse(result) is not JsonObject report ||
            report["streams"] is not JsonArray streams || report["packets"] is not JsonArray { Count: > 0 } packets)
            return null;

        foreach (var stream in streams.OfType<JsonObject>())
        {
            if (stream["codec_type"]?.GetValue<string>() != "video")
                continue;

            var width = stream["width"]?.GetValue<int>() ?? 0;
            var height = stream["height"]?.GetValue<int>() ?? 0;
            if (width <= 0 || height <= 0 || width > Options.MaximumDimension || height > Options.MaximumDimension ||
                (long)width * height > Options.MaximumPixels)
                return null;
        }

        foreach (var packet in packets.OfType<JsonObject>())
            packet.Remove("pos");

        if (report["format"] is JsonObject format)
        {
            foreach (var field in new[] { "filename", "size", "bit_rate", "probe_score" })
                format.Remove(field);
        }

        return report;
    }
}