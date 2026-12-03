using FilePorter.Application.Contracts.Files;
using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces.Operations;
using FilePorter.Application.Interfaces;
using FilePorter.Application.Services.Files;
using FilePorter.Application.Services.Operations;
using FilePorter.Application.Services.Scanning;
using FilePorter.Application.Services.Uploads;
using FilePorter.Application.Services;
using FilePorter.Domain.Exceptions;
using FilePorter.Infrastructure.BackgroundServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using FileAccess = FilePorter.Application.Services.FileAccess;

namespace FilePorter.Framework.Extensions;

public static class FilePorterRegistration
{
    public static IServiceCollection AddFilePorter(
        this IServiceCollection services,
        Action<FilePorterBuilder> configure)
    {
        FilePorterConfigurationException.ThrowIfNull(services);
        FilePorterConfigurationException.ThrowIfNull(configure);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(FilePorterLogging)))
            throw new FilePorterConfigurationException("FilePorter is already configured for this service collection.");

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
            services.AddScoped<FileAccess>();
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
    public static async Task InitializeFilePorterAsync(
        this IServiceProvider provider,
        CancellationToken cancellationToken = default)
    {
        FilePorterConfigurationException.ThrowIfNull(provider);
        await using var scope = provider.CreateAsyncScope();
        var metadata = scope.ServiceProvider.GetService<IMetadataStore>()
            ?? throw new FilePorterConfigurationException("Register FilePorter before initializing the catalog.");

        await metadata.InitializeAsync(cancellationToken);
    }

    private static void RequireOne<T>(IServiceCollection services)
    {
        if (services.Count(descriptor => descriptor.ServiceType == typeof(T) && !descriptor.IsKeyedService) != 1)
            throw new FilePorterConfigurationException($"Register exactly one {typeof(T).Name}.");
    }
}