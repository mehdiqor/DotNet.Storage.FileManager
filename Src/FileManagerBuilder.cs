using FileManager.Application.Interfaces;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager;

/// <summary>Registration surface for first-party and third-party adapters.</summary>
public sealed class FileManagerBuilder
{
    internal FileManagerBuilder(IServiceCollection services) => Services = services;

    public IServiceCollection Services { get; }

    /// <summary>Configures upload limits, allowed formats and verification policy.</summary>
    public FileManagerBuilder ConfigureUploads(Action<FileUploadOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new FileUploadOptions();
        configure(options);
        if (options.SessionLifetime <= TimeSpan.Zero || options.SessionLifetime > TimeSpan.FromDays(7) ||
            options.SpoolQuotaBytes <= 0 || string.IsNullOrWhiteSpace(options.SpoolDirectory))
            throw new ArgumentException("Configure a positive upload quota and a session lifetime of at most seven days.", nameof(configure));
        Services.AddSingleton(options);
        return this;
    }

    /// <summary>Configures link lifetime and grace-period cleanup.</summary>
    public FileManagerBuilder ConfigureLifecycle(Action<FileLifecycleOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new FileLifecycleOptions();
        configure(options);
        if (options.MaximumDownloadLinkLifetime <= TimeSpan.Zero ||
            options.MaximumDownloadLinkLifetime > TimeSpan.FromDays(7) ||
            options.CleanupGracePeriod < options.MaximumDownloadLinkLifetime || options.CleanupLease <= TimeSpan.Zero)
            throw new ArgumentException("Cleanup grace must cover the maximum download link lifetime and use a positive lease.", nameof(configure));

        Services.AddSingleton(options);
        return this;
    }

    /// <summary>Sets the host authorization policy for SDK operations.</summary>
    public FileManagerBuilder UseAuthorization<T>() where T : class, IFileAccessPolicy
    {
        Services.AddScoped<IFileAccessPolicy, T>();
        return this;
    }

    /// <summary>Registers a scoped metadata provider. Its constructor can reuse host-owned services.</summary>
    public FileManagerBuilder UseMetadata<T>() where T : class, IMetadataStore
    {
        Services.AddScoped<IMetadataStore, T>();
        return this;
    }

    /// <summary>Registers a scoped object storage provider.</summary>
    public FileManagerBuilder UseStorage<T>() where T : class, IObjectStorage
    {
        Services.AddScoped<IObjectStorage, T>();
        return this;
    }
}