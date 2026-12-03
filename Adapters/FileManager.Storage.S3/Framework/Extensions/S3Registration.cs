using Amazon.S3;
using FileManager.Storage.S3.Application.Contracts;
using FileManager.Storage.S3.Infrastructure.Services;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.S3.Framework.Extensions;

public static class S3Registration
{
    public static FilePorterBuilder UseS3(this FilePorterBuilder builder, S3Options options)
    {
        FilePorterConfigurationException.ThrowIfNull(options);
        S3Service.Validate(options);
        builder.Services.AddSingleton<IObjectStorage>(_ => new S3Service(options));
        return builder;
    }

    /// <summary>Reuses a configured client owned by the host.</summary>
    public static FilePorterBuilder UseS3(
        this FilePorterBuilder builder,
        IAmazonS3 client,
        string bucketName,
        string? storeIdentity = null)
    {
        FilePorterConfigurationException.ThrowIfNull(client);
        return builder.UseS3(_ => client, bucketName, storeIdentity);
    }

    public static FilePorterBuilder UseS3(
        this FilePorterBuilder builder,
        Func<IServiceProvider, IAmazonS3> client,
        string bucketName,
        string? storeIdentity = null)
    {
        FilePorterConfigurationException.ThrowIfNull(client);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(bucketName);
        builder.Services.AddSingleton<IObjectStorage>(provider => new S3Service(
            new S3Options { BucketName = bucketName, StoreIdentity = storeIdentity }, client(provider)));
        return builder;
    }
}