using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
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
        services.Configure<ClamAvOptions>(configuration);
        services.AddSingleton<IVirusScanningService, ClamAvScanningService>();

        return services;
    }
}