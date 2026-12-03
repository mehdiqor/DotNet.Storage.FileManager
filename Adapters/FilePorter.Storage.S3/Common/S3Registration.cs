using Amazon.S3;
using FilePorter.Storage.S3.Contracts;
using FilePorter.Storage.S3.Infrastructure;
using FilePorter.Application.Interfaces;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Storage.S3.Common;

public static class S3Registration
{
    public static FilePorterBuilder UseS3(this FilePorterBuilder builder, S3Options options)
    {
        FilePorterConfigurationException.ThrowIfNull(options);
        S3Service.Validate(options);
        builder.Services.AddSingleton<IObjectStorage>(_ => new S3Service(options));
        return builder;
    }

    /// <summary>The host retains ownership of the supplied client.</summary>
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