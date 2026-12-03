using FilePorter.Processing.Media.Contracts;
using FilePorter.Processing.Media.Infrastructure;
using FilePorter.Application.Contracts;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Processing.Media.Common;

public static class NativeMediaRegistration
{
    /// <summary>Requires the native tools configured in <see cref="NativeMediaOptions"/>.</summary>
    public static FilePorterBuilder UseNativeMedia(
        this FilePorterBuilder builder,
        MediaOptimizationOptions optimization,
        NativeMediaOptions? tools = null)
    {
        tools ??= new NativeMediaOptions();
        if (tools.MaximumDimension <= 0 || tools.MaximumPixels <= 0 || tools.MemoryBytes <= 0 || tools.DiskBytes <= 0 ||
            tools.MaximumProbeBytes <= 0 || tools.ProcessTimeout is { } time && time <= TimeSpan.Zero)
            throw new FilePorterConfigurationException("Configure positive native media resource limits.", nameof(tools));

        builder.Services.AddSingleton(tools);
        return builder.ConfigureMediaOptimization(optimization)
            .AddMediaOptimizer<PngOptimizer>("image/png")
            .AddMediaOptimizer<Mp4Optimizer>("video/mp4")
            .AddMediaOptimizer<JpegOptimizer>("image/jpeg");
    }
}