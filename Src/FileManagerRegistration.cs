using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Interfaces.Import;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Interfaces.Uploads;
using FileManager.Application.Services;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Import;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Application.Services.Uploads;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using FileAccess = FileManager.Application.Services.FileAccess;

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
            services.AddScoped<StorageMigrationCopy>();
            services.AddScoped<IStorageMigration, StorageMigration>();
            services.AddScoped<IStorageInventory, StorageInventory>();
            services.AddScoped<OptimizationWork>();
            services.AddScoped<OptimizationCandidate>();
            services.AddScoped<Func<string, IMediaOptimizer?>>(provider => mediaType =>
                provider.GetKeyedService<IMediaOptimizer>(mediaType) ?? provider.GetKeyedService<IMediaOptimizer>("*"));
            services.AddScoped<RepresentationOptimizationRunner>();
            services.AddScoped<IRepresentationOptimizer, RepresentationOptimizer>();
            services.AddScoped<UploadSessionClaims>();
            services.AddScoped<UploadStaging>();
            services.AddScoped<UploadTargetPublisher>();
            services.AddScoped<StreamUploads>();
            services.AddScoped<DirectUploadSessions>();
            services.AddScoped<FileMetadataEditor>();
            services.AddScoped<UploadReconciliation>();
            services.AddScoped<IFileUploads, FileUploads>();
            services.TryAddSingleton<FileLifecycleOptions>();
            services.AddScoped<FileVisibility>();
            services.AddScoped<FileContentReader>();
            services.AddScoped<IFileReader, FileReader>();
            services.AddScoped<IFileReferences, FileReferences>();
            services.AddScoped<ContentPins>();
            services.AddScoped<FileStorageCleanup>();
            services.AddScoped<RepresentationRetirement>();
            services.AddScoped<FileDeletionCleanup>();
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