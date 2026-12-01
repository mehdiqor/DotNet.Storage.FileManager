using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.S3;

/// <summary>Registers the S3 integration using host configuration.</summary>
public static class S3Registration
{
    /// <summary>Adds S3 and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerS3(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.Configure<S3Options>(configuration);
        services.AddSingleton<IObjectStorage, S3Service>();

        return services;
    }

    /// <summary>Selects S3 independently of the metadata and event configuration.</summary>
    public static FileManagerBuilder UseS3(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerS3(configuration);
        return builder;
    }
}