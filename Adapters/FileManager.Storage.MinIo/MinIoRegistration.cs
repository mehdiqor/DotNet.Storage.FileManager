using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FileManager.Storage.MinIo;

/// <summary>Registers MinIO through its S3 protocol.</summary>
public static class MinIoRegistration
{
    public static IServiceCollection AddFileManagerMinIo(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MinIoOptions>(configuration);
        services.AddSingleton<IObjectStorage>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<MinIoOptions>>().Value;
            var endpoint = options.Endpoint.Contains("://", StringComparison.Ordinal)
                ? options.Endpoint
                : $"{(options.UseSsl ? "https" : "http")}://{options.Endpoint}";
            return new S3Service(Options.Create(new S3Options
            {
                ServiceUrl = endpoint,
                AccessKey = options.AccessKey,
                SecretKey = options.SecretKey,
                BucketName = options.BucketName,
                Region = options.Region ?? "us-east-1",
                StoreIdentity = options.StoreIdentity,
                ForcePathStyle = true
            }));
        });

        return services;
    }

    public static FileManagerBuilder UseMinIo(this FileManagerBuilder builder, IConfiguration configuration)
    {
        builder.Services.AddFileManagerMinIo(configuration);
        return builder;
    }
}