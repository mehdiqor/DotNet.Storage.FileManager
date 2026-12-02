using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Uploads;
using FileManager.Infrastructure.BackgroundServices.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FileManager.Application.Services.Operations;

public static class MediaOptimizationRegistration
{
    public static FileManagerBuilder UseMediaOptimizer<T>(this FileManagerBuilder builder, MediaOptimizationOptions options)
        where T : class, IMediaOptimizer =>
        builder.ConfigureMediaOptimization(options).AddMediaOptimizer<T>("*");

    /// <summary>Enables background processing for the configured purposes.</summary>
    public static FileManagerBuilder ConfigureMediaOptimization(this FileManagerBuilder builder, MediaOptimizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaximumInputBytes <= 0 || !double.IsFinite(options.MinimumSavings) ||
            options.MinimumSavings is <= 0 or >= 1 || options.ConcurrentJobs <= 0 ||
            options.JobTimeout is { } timeout && (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromDays(1)) ||
            (options.PollInterval is { } interval && interval <= TimeSpan.Zero) ||
            (options.Start is null) != (options.End is null) || (options.Start is not null && options.Start == options.End))
            throw new ArgumentException("Configure valid optimization resource limits and a complete scheduling window.", nameof(options));

        var conversions = options.Conversions?.ToArray() ?? [];
        if (conversions.Any(x => !options.Purposes.Contains(x.Purpose) ||
                !MediaFormatCatalog.IsKnown(x.SourceMediaType) || !MediaFormatCatalog.IsKnown(x.TargetMediaType) ||
                x.SourceMediaType == x.TargetMediaType) ||
            conversions.GroupBy(x => (x.Purpose, x.SourceMediaType)).Any(group => group.Count() > 1))
            throw new ArgumentException("Configure one valid conversion per purpose and source format.", nameof(options));

        builder.Services.AddSingleton(options with
        {
            Purposes = options.Purposes.ToHashSet(StringComparer.Ordinal),
            Conversions = conversions
        });
        builder.Services.AddSingleton(new OptimizationGate(options.ConcurrentJobs));
        builder.Services.AddHostedService<MediaOptimizationWorker>();
        return builder;
    }

    /// <summary>Registers a format handler. An exact media type takes precedence over the optional fallback.</summary>
    public static FileManagerBuilder AddMediaOptimizer<T>(this FileManagerBuilder builder, string mediaType)
        where T : class, IMediaOptimizer
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        if (builder.Services.Any(x => x.ServiceType == typeof(IMediaOptimizer) && Equals(x.ServiceKey, mediaType)))
            throw new ArgumentException("An optimizer is already registered for this media type.", nameof(mediaType));

        builder.Services.TryAddScoped<T>();
        builder.Services.AddKeyedScoped<IMediaOptimizer>(mediaType, (provider, _) => provider.GetRequiredService<T>());
        return builder;
    }
}