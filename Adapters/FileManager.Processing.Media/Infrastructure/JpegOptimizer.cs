using FileManager.Processing.Media.Application.Contracts;
using FileManager.Processing.Media.Common;

namespace FileManager.Processing.Media.Infrastructure;

internal sealed class JpegOptimizer(NativeMediaOptions options)
    : NativeMediaOptimizer(options, "image/jpeg", "jpeg", "image/webp", "webp")
{
    protected override async Task<bool> CreateCandidateAsync(
        string source,
        string destination,
        string directory,
        long length,
        CancellationToken ct)
    {
        var limits = Limits();
        const string fields = "%n|%w|%h|%[colorspace]|%[orientation]|%[profiles]|%c|%#";
        var before = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. limits, $"JPEG:{source}", "-format", fields, "info:"],
            directory,
            Options,
            ct);
        var values = before?.Split('|');
        if (values is not { Length: 8 } || values[0] != "1" ||
            !int.TryParse(values[1], out var width) || !int.TryParse(values[2], out var height) ||
            width <= 0 || height <= 0 || width > Options.MaximumDimension || height > Options.MaximumDimension ||
            (long)width * height > Options.MaximumPixels || values[3] != "sRGB" ||
            values[4] != "Undefined" || values[5].Length != 0 || values[6].Length != 0)
            return false;

        var encoded = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. limits, $"JPEG:{source}", "-define", "webp:lossless=true", $"WEBP:{destination}"],
            directory,
            Options,
            ct);
        if (encoded is null)
            return false;

        var after = await NativeCommand.RunAsync(
            Options.ImageMagick,
            [.. limits, $"WEBP:{destination}", "-format", fields, "info:"],
            directory,
            Options,
            ct);
        return before == after;
    }
}