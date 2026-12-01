using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.SeaweedFs;

/// <summary>Registers the SeaweedFs integration using host configuration.</summary>
public static class SeaweedFsRegistration
{
    /// <summary>Adds SeaweedFs and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerSeaweedFs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.Configure<SeaweedFsOptions>(configuration);
        services.AddHttpClient("SeaweedFS");
        services.AddSingleton<IObjectStorage, SeaweedFsService>();

        return services;
    }

    /// <summary>Selects SeaweedFs independently of the metadata and event configuration.</summary>
    public static FileManagerBuilder UseSeaweedFs(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerSeaweedFs(configuration);
        return builder;
    }
}