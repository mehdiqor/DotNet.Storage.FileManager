using FileManager.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.SeaweedFs;

/// <summary>Registers the SeaweedFs integration using host configuration.</summary>
public static class SeaweedFsRegistration
{
    /// <summary>Adds SeaweedFs and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerSeaweedFs(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Register(services, configuration.Get<SeaweedFsOptions>() ?? new SeaweedFsOptions());
    }

    /// <summary>Selects the filer from typed options.</summary>
    public static FileManagerBuilder UseSeaweedFs(this FileManagerBuilder builder, SeaweedFsOptions options)
    {
        Register(builder.Services, options);
        return builder;
    }

    private static IServiceCollection Register(IServiceCollection services, SeaweedFsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Uri.TryCreate(options.FilerUrl, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || options.TimeoutSeconds <= 0)
            throw new ArgumentException("Supply an HTTP or HTTPS filer endpoint and a positive timeout.", nameof(options));

        ArgumentException.ThrowIfNullOrWhiteSpace(options.BucketName);
        services.AddLogging();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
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