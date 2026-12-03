using System.Buffers.Binary;
using System.Security.Cryptography;
using FileManager.Processing.Media.Application.Contracts;
using FileManager.Processing.Media.Common;

namespace FileManager.Processing.Media.Infrastructure;

internal sealed class PngOptimizer(NativeMediaOptions options)
    : NativeMediaOptimizer(options, "image/png", "png", "image/png", "png")
{
    protected override async Task<bool> CreateCandidateAsync(
        string source,
        string destination,
        string directory,
        long length,
        CancellationToken ct)
    {
        var header = await PngFingerprintAsync(source, ct);
        if (header is null)
            return false;

        var arguments = Limits();
        var encoded = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. arguments, $"PNG:{source}", "-define", "png:exclude-chunk=date,time", "-define", "png:compression-level=9", $"PNG:{destination}"],
            directory,
            Options,
            ct);
        if (encoded is null || !File.Exists(destination) || header != await PngFingerprintAsync(destination, ct))
            return false;

        var fields = "%m|%w|%h|%[channels]|%[colorspace]|%#\\n";
        var before = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. arguments, $"PNG:{source}", "-format", fields, "info:"],
            directory,
            Options,
            ct);
        var after = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. arguments, $"PNG:{destination}", "-format", fields, "info:"],
            directory,
            Options,
            ct);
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
                if (width == 0 || height == 0 || width > Options.MaximumDimension || height > Options.MaximumDimension ||
                    width * (ulong)height > (ulong)Options.MaximumPixels)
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
}