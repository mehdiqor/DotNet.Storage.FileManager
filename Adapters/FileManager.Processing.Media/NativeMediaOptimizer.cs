using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using FileManager.Operations;

namespace FileManager.Processing.Media;

/// <summary>Conservative PNG recompression and MP4 remux. Publishes only candidates with equivalent content.</summary>
public sealed class NativeMediaOptimizer(NativeMediaOptions options) : IMediaOptimizer
{
    public async Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken)
    {
        var extension = input.MediaType switch { "image/png" => "png", "video/mp4" => "mp4", _ => null };
        if (extension is null || input.Length <= 0 || input.Length > options.DiskBytes / 2)
            return null;

        var root = options.ScratchDirectory ?? Path.GetTempPath();
        Directory.CreateDirectory(root);
        var directory = Directory.CreateTempSubdirectory("filemanager-media-").FullName;
        if (options.ScratchDirectory is not null)
        {
            var target = Path.Combine(root, Path.GetFileName(directory));
            Directory.Delete(directory);
            directory = OperatingSystem.IsWindows()
                ? Directory.CreateDirectory(target).FullName
                : Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        }

        var source = Path.Combine(directory, $"input.{extension}");
        var candidate = Path.Combine(directory, $"output.{extension}");
        try
        {
            await using (var file = File.Create(source))
            {
                await input.Content.CopyToAsync(file, cancellationToken);
                if (file.Length != input.Length)
                    return null;
            }

            var valid = extension == "png"
                ? await OptimizePngAsync(source, candidate, directory, cancellationToken)
                : await RemuxAsync(source, candidate, directory, input.Length, cancellationToken);
            if (!valid || !File.Exists(candidate) || new FileInfo(candidate).Length >= input.Length)
                return null;

            // Move the verified output out of the scratch directory and give it delete-on-close ownership.
            var result = Path.Combine(root, $"filemanager-candidate-{Guid.NewGuid():N}.{extension}");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(candidate, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(candidate, result);
            try
            {
                return new FileStream(result, FileMode.Open, FileAccess.Read, FileShare.Read,
                    4096, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            }
            catch
            {
                File.Delete(result);
                throw;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private async Task<bool> OptimizePngAsync(string source, string destination, string directory, CancellationToken ct)
    {
        var header = await PngFingerprintAsync(source, ct);
        if (header is null)
            return false;

        var arguments = Limits();
        var encoded = await NativeCommand.RunAsync(options.ImageMagick,
            [.. arguments, $"PNG:{source}", "-define", "png:exclude-chunk=date,time", "-define", "png:compression-level=9", $"PNG:{destination}"],
            directory, options, ct);
        if (encoded is null || !File.Exists(destination) || header != await PngFingerprintAsync(destination, ct))
            return false;

        var fields = "%m|%w|%h|%[channels]|%[colorspace]|%#\\n";
        var before = await NativeCommand.RunAsync(options.ImageMagick,
            [.. arguments, $"PNG:{source}", "-format", fields, "info:"], directory, options, ct);
        var after = await NativeCommand.RunAsync(options.ImageMagick,
            [.. arguments, $"PNG:{destination}", "-format", fields, "info:"], directory, options, ct);
        return !string.IsNullOrWhiteSpace(before) && before == after;
    }

    private async Task<string?> PngFingerprintAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var header = new byte[8];
        await file.ReadExactlyAsync(header, ct);
        if (!header.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return null;

        var buffer = new byte[8192];
        while (file.Position < file.Length)
        {
            await file.ReadExactlyAsync(header, ct);
            var length = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (length + 4L > file.Length - file.Position || header.AsSpan(4, 4).SequenceEqual("acTL"u8))
                return null;

            if (header.AsSpan(4, 4).SequenceEqual("IHDR"u8))
            {
                if (length != 13)
                    return null;
                await file.ReadExactlyAsync(buffer.AsMemory(0, 17), ct);
                var width = BinaryPrimitives.ReadUInt32BigEndian(buffer);
                var height = BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(4));
                if (width == 0 || height == 0 || width > options.MaximumDimension || height > options.MaximumDimension ||
                    width * (ulong)height > (ulong)options.MaximumPixels)
                    return null;

                hash.AppendData(header);
                hash.AppendData(buffer.AsSpan(0, 17));
                continue;
            }

            var kind = System.Text.Encoding.ASCII.GetString(header, 4, 4);
            var preserve = kind is "PLTE" or "tRNS" or "iCCP" or "sRGB" or "cICP" or "cHRM" or "gAMA" or "eXIf" or
                "pHYs" or "sBIT" or "bKGD" or "tEXt" or "zTXt" or "iTXt" or "sPLT";
            if (!preserve)
            {
                file.Seek(length + 4L, SeekOrigin.Current);
                continue;
            }

            hash.AppendData(header);
            var remaining = length + 4L;
            while (remaining > 0)
            {
                var chunk = (int)Math.Min(remaining, buffer.Length);
                await file.ReadExactlyAsync(buffer.AsMemory(0, chunk), ct);
                hash.AppendData(buffer.AsSpan(0, chunk));
                remaining -= chunk;
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private async Task<bool> RemuxAsync(string source, string destination, string directory, long length, CancellationToken ct)
    {
        var original = await ProbeAsync(source, directory, ct);
        if (original is null)
            return false;

        var result = await NativeCommand.RunAsync(options.FFmpeg,
            ["-nostdin", "-v", "error", "-max_alloc", Number(options.MemoryBytes), "-protocol_whitelist", "file",
                "-f", "mov", "-enable_drefs", "0", "-i", source, "-map", "0", "-map_metadata", "0", "-map_chapters", "0",
                "-c", "copy", "-movflags", "+faststart", "-fs", Number(length), destination],
            directory, options, ct);
        return result is not null && JsonNode.DeepEquals(original, await ProbeAsync(destination, directory, ct));
    }

    private async Task<JsonNode?> ProbeAsync(string path, string directory, CancellationToken ct)
    {
        var result = await NativeCommand.RunAsync(options.FFprobe,
            ["-v", "error", "-max_alloc", Number(options.MemoryBytes), "-protocol_whitelist", "file", "-f", "mov",
                "-enable_drefs", "0", "-show_format", "-show_streams", "-show_chapters", "-show_packets",
                "-show_data_hash", "sha256", "-of", "json", path], directory, options, ct);
        if (result is null || JsonNode.Parse(result) is not JsonObject report ||
            report["streams"] is not JsonArray streams || report["packets"] is not JsonArray { Count: > 0 } packets)
            return null;

        foreach (var stream in streams.OfType<JsonObject>())
        {
            if (stream["codec_type"]?.GetValue<string>() != "video")
                continue;

            var width = stream["width"]?.GetValue<int>() ?? 0;
            var height = stream["height"]?.GetValue<int>() ?? 0;
            if (width <= 0 || height <= 0 || width > options.MaximumDimension || height > options.MaximumDimension ||
                (long)width * height > options.MaximumPixels)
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

    private string[] Limits() =>
        ["-limit", "thread", "1", "-limit", "memory", Number(options.MemoryBytes), "-limit", "map", "0",
            "-limit", "disk", Number(options.DiskBytes / 2), "-limit", "width", Number(options.MaximumDimension),
            "-limit", "height", Number(options.MaximumDimension), "-limit", "area", Number(options.MaximumPixels)];

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}