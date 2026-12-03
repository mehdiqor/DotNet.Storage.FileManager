using FileManager.Processing.Media.Application.Contracts;
using FileManager.Processing.Media.Infrastructure.Services;
using FilePorter.Application.Contracts.Operations;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Processing.Media.Framework.Extensions;

/// <summary>Registers native format handlers through the FilePorter builder.</summary>
public static class NativeMediaRegistration
{
    /// <summary>Enables inline media processing for supported formats using host-installed tools.</summary>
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