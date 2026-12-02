using FileManager.Application.Interfaces;
using FileManager.Storage.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.MinIo;

/// <summary>Registers MinIO through its S3 protocol.</summary>
public static class MinIoRegistration
{
    public static IServiceCollection AddFileManagerMinIo(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Register(services, configuration.Get<MinIoOptions>() ?? new MinIoOptions());
    }

    /// <summary>Selects MinIO from typed options.</summary>
    public static FileManagerBuilder UseMinIo(this FileManagerBuilder builder, MinIoOptions options)
    {
        Register(builder.Services, options);
        return builder;
    }

    private static IServiceCollection Register(IServiceCollection services, MinIoOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Endpoint);
        var endpoint = options.Endpoint.Contains("://", StringComparison.Ordinal)
            ? options.Endpoint
            : $"{(options.UseSsl ? "https" : "http")}://{options.Endpoint}";
        var settings = new S3Options
        {
            ServiceUrl = endpoint,
            AccessKey = options.AccessKey,
            SecretKey = options.SecretKey,
            BucketName = options.BucketName,
            Region = options.Region ?? "us-east-1",
            StoreIdentity = options.StoreIdentity,
            ForcePathStyle = true
        };
        services.AddSingleton<IObjectStorage>(_ => S3Registration.CreateStorage(settings));
        return services;
    }

    public static FileManagerBuilder UseMinIo(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerMinIo(configuration);
        return builder;
    }
}