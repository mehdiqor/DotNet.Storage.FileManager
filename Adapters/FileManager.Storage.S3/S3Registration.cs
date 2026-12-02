using Amazon.S3;
using Microsoft.Extensions.Options;
using FileManager.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.S3;

/// <summary>Registers the S3 integration using host configuration.</summary>
public static class S3Registration
{
    /// <summary>Creates an unmanaged-by-DI S3 adapter. Dispose the returned instance after use.</summary>
    public static IObjectStorage CreateStorage(S3Options options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new S3Service(Options.Create(options));
    }

    /// <summary>Adds S3 and binds the supplied options section.</summary>
    public static IServiceCollection AddFileManagerS3(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.Get<S3Options>() ?? new S3Options();
        S3Service.Validate(options);
        services.AddSingleton(_ => CreateStorage(options));
        return services;
    }

    /// <summary>Selects S3 from typed settings. Unset credentials use the AWS credential chain.</summary>
    public static FileManagerBuilder UseS3(this FileManagerBuilder builder, S3Options options)
    {
        ArgumentNullException.ThrowIfNull(options);
        S3Service.Validate(options);
        builder.Services.AddSingleton(_ => CreateStorage(options));
        return builder;
    }

    /// <summary>Reuses an S3 client supplied and disposed by the host.</summary>
    public static FileManagerBuilder UseS3(this FileManagerBuilder builder, S3Options options,
        Func<IServiceProvider, IAmazonS3> clientFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clientFactory);
        S3Service.Validate(options);
        builder.Services.AddSingleton<IObjectStorage>(provider => new S3Service(options, clientFactory(provider)));
        return builder;
    }

    /// <summary>Selects S3 independently of the metadata and event configuration.</summary>
    public static FileManagerBuilder UseS3(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerS3(configuration);
        return builder;
    }
}