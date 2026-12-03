using Amazon.S3;
using FileManager.Storage.MinIo.Application.Contracts;
using FileManager.Storage.S3.Application.Contracts;
using FileManager.Storage.S3.Framework.Extensions;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;

namespace FileManager.Storage.MinIo.Framework.Extensions;

public static class MinIoRegistration
{
    public static FilePorterBuilder UseMinIo(this FilePorterBuilder builder, MinIoOptions options)
    {
        FilePorterConfigurationException.ThrowIfNull(options);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.Endpoint);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.AccessKey);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.SecretKey);
        var endpoint = options.Endpoint.Contains("://", StringComparison.Ordinal)
            ? options.Endpoint
            : $"{(options.UseSsl ? "https" : "http")}://{options.Endpoint}";
        return builder.UseS3(new S3Options
        {
            ServiceUrl = endpoint,
            AccessKey = options.AccessKey,
            SecretKey = options.SecretKey,
            BucketName = options.BucketName,
            Region = options.Region ?? "us-east-1",
            StoreIdentity = options.StoreIdentity,
            ForcePathStyle = true
        });
    }

    public static FilePorterBuilder UseMinIo(
        this FilePorterBuilder builder,
        IAmazonS3 client,
        string bucketName,
        string? storeIdentity = null) =>
        builder.UseS3(client, bucketName, storeIdentity);
}