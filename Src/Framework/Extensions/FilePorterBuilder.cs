using FilePorter.Application.Contracts.Files;
using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces.Operations;
using FilePorter.Application.Interfaces;
using FilePorter.Application.Services.Operations;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Framework.Extensions;

public sealed class FilePorterBuilder
{
    internal FilePorterBuilder(IServiceCollection services) => Services = services;

    public IServiceCollection Services { get; }
    internal bool LoggingEnabled { get; private set; } = true;

    public FilePorterBuilder EnableLogging(bool enabled = true)
    {
        LoggingEnabled = enabled;
        return this;
    }

    public FilePorterBuilder ConfigureUploads(Action<FileUploadOptions> configure)
    {
        FilePorterConfigurationException.ThrowIfNull(configure);
        var options = new FileUploadOptions();
        configure(options);
        if (options.SessionLifetime <= TimeSpan.Zero || options.SessionLifetime > TimeSpan.FromDays(7) ||
            options.SpoolQuotaBytes <= 0 || string.IsNullOrWhiteSpace(options.SpoolDirectory) ||
            options.Purposes.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value.MaximumBytes <= 0 || pair.Value.MediaTypes.Count == 0))
            throw new FilePorterConfigurationException("Supply valid upload policies, spool settings and a session lifetime of at most seven days.", nameof(configure));

        Services.AddSingleton(options);
        return this;
    }

    public FilePorterBuilder ConfigureLifecycle(Action<FileLifecycleOptions> configure)
    {
        FilePorterConfigurationException.ThrowIfNull(configure);
        var options = new FileLifecycleOptions();
        configure(options);
        if (options.MaximumDownloadLinkLifetime <= TimeSpan.Zero ||
            options.MaximumDownloadLinkLifetime > TimeSpan.FromDays(7) ||
            options.CleanupGracePeriod < options.MaximumDownloadLinkLifetime || options.CleanupGracePeriod > TimeSpan.FromDays(7) ||
            options.CleanupLease <= TimeSpan.Zero || options.CleanupLease > TimeSpan.FromHours(1))
            throw new FilePorterConfigurationException("Supply a bounded cleanup lease and a grace period that covers signed downloads.", nameof(configure));

        Services.AddSingleton(options);
        return this;
    }

    public FilePorterBuilder UseAuthorization<T>() where T : class, IFileAccessPolicy
    {
        Services.AddScoped<IFileAccessPolicy, T>();
        return this;
    }

    public FilePorterBuilder UseMetadata<T>() where T : class, IMetadataStore
    {
        Services.AddScoped<IMetadataStore, T>();
        return this;
    }

    public FilePorterBuilder UseStorage<T>() where T : class, IObjectStorage
    {
        Services.AddScoped<IObjectStorage, T>();
        return this;
    }

    public FilePorterBuilder EnableScanning(FileScanningOptions options)
    {
        FilePorterConfigurationException.ThrowIfNull(options);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.Policy);
        if (options.Interval <= TimeSpan.Zero || options.LeaseDuration <= TimeSpan.Zero ||
            options.Interval > TimeSpan.FromDays(1) || options.LeaseDuration > TimeSpan.FromHours(1))
            throw new FilePorterConfigurationException("Supply a valid scan interval and lease.", nameof(options));

        Services.AddSingleton(options);
        return this;
    }

    public FilePorterBuilder UseScanner<T>(FileScanningOptions options) where T : class, IVirusScanningService
    {
        Services.AddScoped<IVirusScanningService, T>();
        return EnableScanning(options);
    }

    public FilePorterBuilder ConfigureMediaOptimization(MediaOptimizationOptions options)
    {
        FilePorterConfigurationException.ThrowIfNull(options);
        if (options.MaximumInputBytes <= 0 || options.ConcurrentJobs <= 0 || !double.IsFinite(options.MinimumSavings) ||
            options.MinimumSavings is < 0 or >= 1 ||
            (options.JobTimeout is { } timeout && (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromHours(1))) ||
            options.Conversions?.GroupBy(rule => (rule.Purpose, rule.SourceMediaType)).Any(group => group.Count() > 1) == true)
            throw new FilePorterConfigurationException("Supply valid optimizer limits and at most one conversion per purpose and source type.", nameof(options));

        Services.AddSingleton(_ => new OptimizationLimits(options));
        return this;
    }

    public FilePorterBuilder AddMediaOptimizer<T>(string mediaType) where T : class, IMediaOptimizer
    {
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(mediaType);
        Services.AddKeyedScoped<IMediaOptimizer, T>(mediaType);
        return this;
    }
}