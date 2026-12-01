using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
using FileManager.Scanning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Processing.ClamAv;

/// <summary>Registers the ClamAv integration using host configuration.</summary>
public static class ClamAvRegistration
{
    /// <summary>Adds ClamAv and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerClamAv(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.AddOptions<ClamAvOptions>().Bind(configuration).Validate(settings =>
            !string.IsNullOrWhiteSpace(settings.Server) && settings.Port is > 0 and <= 65535 &&
            settings.MaxFileSizeBytes >= 0 && settings.ConnectionTimeoutSeconds > 0 && settings.ScanTimeoutSeconds > 0,
            "Configure a valid ClamAV endpoint, size limit and timeouts.");
        services.AddSingleton<IVirusScanningService, ClamAvScanningService>();

        return services;
    }

    /// <summary>Enables ClamAV scanning, including autonomous recovery in a generic host.</summary>
    public static FileManagerBuilder UseClamAv(this FileManagerBuilder builder, IConfiguration configuration,
        FileScanningOptions options)
    {
        builder.Services.AddFileManagerClamAv(configuration);
        return builder.EnableScanning(options);
    }
}