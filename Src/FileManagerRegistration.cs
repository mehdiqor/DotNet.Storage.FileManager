using FileManager.Application.Interfaces;
using FileManager.Persistence;
using FileManager.Uploads;
using FileManager.Files;
using FileManager.Scanning;
using FileManager.Operations;
using FileManager.Import;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager;

/// <summary>Configures a provider-neutral metadata store and an independent object store.</summary>
public static class FileManagerRegistration
{
    /// <summary>Registers one metadata store and one object store in the supplied service collection.</summary>
    public static IServiceCollection AddFileManager(
        this IServiceCollection services, Action<FileManagerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        if (services.Any(descriptor => descriptor.ServiceType == typeof(FileManagerBuilder)))
            throw new InvalidOperationException("FileManager is already configured for this service collection.");

        var builder = new FileManagerBuilder(services);
        var originalServices = services.ToArray();

        try
        {
            configure(builder);
            RequireOne<IMetadataStore>(services, "Choose one metadata provider or register one IMetadataStore.");
            RequireOne<IObjectStorage>(services, "Choose one object storage provider or register one IObjectStorage.");
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.TryAddSingleton<FileUploadOptions>();
            services.TryAddSingleton<IFileAccessPolicy, DenyFileAccess>();
            services.AddScoped<FileAccess>();
            services.AddSingleton<UploadValidation>();
            services.AddSingleton<UploadSpool>();
            services.AddScoped<BlobPublisher>();
            services.AddScoped<ScanCoordinator>();
            services.AddScoped<ScanState>();
            services.AddScoped<StorageLocations>();
            services.AddScoped<VerifiedObjectTransfer>();
            services.AddScoped<IHistoricalFileImport, HistoricalFileImport>();
            services.AddScoped<IStorageMigration, StorageMigration>();
            services.AddScoped<IStorageInventory, StorageInventory>();
            services.AddScoped<IRepresentationOptimizer, RepresentationOptimizer>();
            services.AddScoped<IFileUploads, FileUploads>();
            services.TryAddSingleton<FileLifecycleOptions>();
            services.AddScoped<IFileReader, FileReader>();
            services.AddScoped<IFileReferences, FileReferences>();
            services.AddScoped<FileCleanup>();
            services.AddScoped<IFileMaintenance, FileMaintenance>();
            services.AddScoped<IFileManager, FileManagerFacade>();
            services.AddSingleton(builder);
        }
        catch
        {
            services.Clear();
            foreach (var descriptor in originalServices)
                services.Add(descriptor);
            throw;
        }

        return services;
    }

    private static void RequireOne<T>(IServiceCollection services, string message)
    {
        if (services.Count(descriptor => descriptor.ServiceType == typeof(T) && !descriptor.IsKeyedService) != 1)
            throw new InvalidOperationException(message);
    }
}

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