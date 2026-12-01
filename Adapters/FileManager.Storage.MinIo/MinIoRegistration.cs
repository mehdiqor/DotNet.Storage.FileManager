using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.MinIo;

/// <summary>Registers the MinIo integration using host configuration.</summary>
public static class MinIoRegistration
{
    /// <summary>Adds MinIo and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerMinIo(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.Configure<MinIoOptions>(configuration);
        services.AddSingleton<IObjectStorage, MinIoService>();

        return services;
    }

    /// <summary>Selects MinIo independently of the metadata and event configuration.</summary>
    public static FileManagerBuilder UseMinIo(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerMinIo(configuration);
        return builder;
    }
}