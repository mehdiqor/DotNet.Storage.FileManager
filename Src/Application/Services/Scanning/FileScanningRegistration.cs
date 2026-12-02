using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces.Scanning;
using FileManager.Infrastructure.BackgroundServices.Scanning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FileManager.Application.Services.Scanning;

public static class FileScanningRegistration
{
    /// <summary>Enables initial scanning and automatic rescan when the host starts its hosted services.</summary>
    public static FileManagerBuilder EnableScanning(this FileManagerBuilder builder, FileScanningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Policy);
        if (options.Interval <= TimeSpan.Zero || options.LeaseDuration < TimeSpan.FromSeconds(3))
            throw new ArgumentException("Set a positive poll interval and a scan lease of at least three seconds.", nameof(options));

        builder.Services.AddSingleton(options);
        builder.Services.TryAddScoped<StoredBlobScanner>();
        builder.Services.TryAddScoped<IFileScanRecovery, FileScanRecovery>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ScanRecoveryWorker>());
        return builder;
    }
}