using FileManager.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Processing.Media;

public sealed record NativeMediaOptions(
    string ImageMagick = "magick", string FFmpeg = "ffmpeg", string FFprobe = "ffprobe",
    int MaximumDimension = 4096, long MaximumPixels = 16_777_216, long MemoryBytes = 128L * 1024 * 1024,
    long DiskBytes = 256L * 1024 * 1024, int MaximumProbeBytes = 4 * 1024 * 1024,
    TimeSpan? ProcessTimeout = null, string? ScratchDirectory = null);

public static class NativeMediaRegistration
{
    public static FileManagerBuilder UseNativeMedia(this FileManagerBuilder builder,
        MediaOptimizationOptions optimization, NativeMediaOptions? tools = null)
    {
        tools ??= new();
        if (tools.MaximumDimension <= 0 || tools.MaximumPixels <= 0 || tools.MemoryBytes <= 0 || tools.DiskBytes <= 0 ||
            tools.MaximumProbeBytes <= 0 || tools.ProcessTimeout is { } time && time <= TimeSpan.Zero)
            throw new ArgumentException("Configure positive native media resource limits.", nameof(tools));

        builder.Services.AddSingleton(tools);
        return builder.UseMediaOptimizer<NativeMediaOptimizer>(optimization);
    }
}