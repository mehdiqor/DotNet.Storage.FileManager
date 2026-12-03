using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Application.Services.Uploads;
using FileManager.Framework.Extensions;
using FileManager.Infrastructure.BackgroundServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FileManager;

public static class FilePorterRegistration
{
    public static IServiceCollection AddFilePorter(this IServiceCollection services, Action<FilePorterBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(FilePorterLogging)))
            throw new InvalidOperationException("FilePorter is already configured for this service collection.");

        var original = services.ToArray();
        try
        {
            var builder = new FilePorterBuilder(services);
            configure(builder);
            RequireOne<IMetadataStore>(services);
            RequireOne<IObjectStorage>(services);
            services.AddSingleton(new FilePorterLogging(builder.LoggingEnabled));
            services.AddSingleton(typeof(FilePorterLog<>));
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<FileUploadOptions>();
            services.TryAddSingleton<FileLifecycleOptions>();
            services.TryAddSingleton<IFileAccessPolicy, DenyFileAccess>();
            services.AddSingleton<UploadSpool>();
            services.AddSingleton<UploadValidation>();
            services.AddScoped<FileManager.Application.Services.FileAccess>();
            services.AddScoped<SessionCatalog>();
            services.AddScoped<UploadFinalizer>();
            services.AddScoped<StreamUploads>();
            services.AddScoped<CatalogCleanup>();
            services.AddScoped<VerifiedObjectTransfer>();
            services.AddScoped<ScanCoordinator>();
            services.AddScoped<InlineOptimization>();
            services.AddScoped<Func<string, IMediaOptimizer?>>(provider => type =>
                provider.GetKeyedService<IMediaOptimizer>(type) ?? provider.GetKeyedService<IMediaOptimizer>("*"));
            services.AddScoped<IFileService, FileService>();
            if (services.Any(descriptor => descriptor.ServiceType == typeof(FileScanningOptions)))
            {
                RequireOne<IVirusScanningService>(services);
                services.AddScoped<ScanRecovery>();
                services.AddHostedService<ScanRecoveryWorker>();
            }
        }
        catch
        {
            services.Clear();
            foreach (var descriptor in original)
                services.Add(descriptor);
            throw;
        }

        return services;
    }

    /// <summary>Installs the compact catalog on an empty prefix or verifies an existing compact installation.</summary>
    public static async Task InitializeFilePorterAsync(this IServiceProvider provider, CancellationToken cancellationToken = default)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMetadataStore>().InitializeAsync(cancellationToken);
    }

    private static void RequireOne<T>(IServiceCollection services)
    {
        if (services.Count(descriptor => descriptor.ServiceType == typeof(T) && !descriptor.IsKeyedService) != 1)
            throw new InvalidOperationException($"Register exactly one {typeof(T).Name}.");
    }
}