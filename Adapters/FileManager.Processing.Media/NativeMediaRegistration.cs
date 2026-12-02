using FileManager.Application.Contracts.Operations;
using FileManager.Application.Services.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Processing.Media;

/// <summary>Registers native format handlers through the FilePorter builder.</summary>
public static class NativeMediaRegistration
{
    /// <summary>Enables background media processing for supported formats using host-installed tools.</summary>
    public static FileManagerBuilder UseNativeMedia(this FileManagerBuilder builder,
        MediaOptimizationOptions optimization, NativeMediaOptions? tools = null)
    {
        tools ??= new NativeMediaOptions();
        if (tools.MaximumDimension <= 0 || tools.MaximumPixels <= 0 || tools.MemoryBytes <= 0 || tools.DiskBytes <= 0 ||
            tools.MaximumProbeBytes <= 0 || tools.ProcessTimeout is { } time && time <= TimeSpan.Zero)
            throw new ArgumentException("Configure positive native media resource limits.", nameof(tools));

        builder.Services.AddSingleton(tools);
        return builder.ConfigureMediaOptimization(optimization)
            .AddMediaOptimizer<PngOptimizer>("image/png")
            .AddMediaOptimizer<Mp4Optimizer>("video/mp4")
            .AddMediaOptimizer<JpegOptimizer>("image/jpeg");
    }
}