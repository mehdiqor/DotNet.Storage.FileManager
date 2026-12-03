using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Interfaces.Operations;

namespace FileManager.Tests.Compact;

public sealed class TestOptimizer : IMediaOptimizer
{
    internal static readonly byte[] WebP = "RIFF0000WEBPsmall"u8.ToArray();
    internal static readonly byte[] SmallerJpeg = [255, 216, 255, 1, 2];

    public async Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken) =>
        (await ProcessAsync(input, cancellationToken))?.Content;

    public async Task<MediaOptimizationResult?> ProcessAsync(
        MediaOptimizationInput input,
        CancellationToken cancellationToken = default)
    {
        var header = new byte[4];
        await input.Content.ReadExactlyAsync(header, cancellationToken);
        return header[3] switch
        {
            1 => new(new MemoryStream([0, 0, 0, 0]), "image/jpeg"),
            2 => new(new MemoryStream(Enumerable.Repeat((byte)255, (int)input.Length).ToArray()), "image/jpeg"),
            _ => input.AllowedOutputMediaType == "image/webp"
                ? new(new MemoryStream(WebP), "image/webp")
                : new(new MemoryStream(SmallerJpeg), "image/jpeg")
        };
    }
}