using System.Net;
using System.Net.Http.Headers;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FileManager.Storage.S3.Application.Contracts;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;

namespace FileManager.Storage.S3.Infrastructure;

/// <summary>Streaming implementation of the S3 protocol, including compatible gateways.</summary>
internal sealed class S3Service : IObjectStorage, IDisposable
{
    private readonly S3Options _options;
    private readonly IAmazonS3 _client;
    private readonly bool _ownsClient;

    public S3Service(S3Options options)
    {
        _options = options;
        Validate(_options);
        _ownsClient = true;

        var config = new AmazonS3Config
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(_options.Region),
            ForcePathStyle = _options.ForcePathStyle
        };
        if (!string.IsNullOrWhiteSpace(_options.ServiceUrl))
        {
            config.ServiceURL = _options.ServiceUrl;
            config.AuthenticationRegion = _options.Region;
        }

        _client = string.IsNullOrEmpty(_options.AccessKey)
            ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(_options.AccessKey, _options.SecretKey), config);
    }

    internal S3Service(S3Options options, IAmazonS3 client)
    {
        _options = options;
        _client = client ?? throw new FilePorterConfigurationException("The S3 factory returned no client.", nameof(client));
    }

    internal static void Validate(S3Options options)
    {
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.BucketName);
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(options.Region);
        if (string.IsNullOrEmpty(options.AccessKey) != string.IsNullOrEmpty(options.SecretKey))
            throw new FilePorterConfigurationException("Supply both S3 credentials or use the AWS credential chain.", nameof(options));

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl) &&
            (!Uri.TryCreate(options.ServiceUrl, UriKind.Absolute, out var endpoint) ||
             endpoint.Scheme is not ("http" or "https")))
            throw new FilePorterConfigurationException("The S3 endpoint must be an absolute HTTP or HTTPS URL.", nameof(options));
    }

    private string Bucket => _options.BucketName;
    private string Endpoint => string.IsNullOrWhiteSpace(_options.ServiceUrl) ? _client.Config.ServiceURL ?? "aws" : _options.ServiceUrl;
    public string Identity => _options.StoreIdentity ?? $"s3:{Endpoint.TrimEnd('/')}/{Bucket}";
    public bool SupportsPrivateLinks => true;

    public async Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null)
    {
        try
        {
            var result = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = Bucket,
                Key = key,
                VersionId = versionId
            }, cancellationToken);
            return new StoredObject(result.ContentLength, result.ETag, result.VersionId, result.Headers.ContentType);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task PutAsync(
        string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default)
    {
        var request = new PutObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            InputStream = content,
            ContentType = mediaType,
            AutoCloseStream = false,
            AutoResetStreamPosition = false,
            UseChunkEncoding = false
        };
        request.Headers.ContentLength = length;
        await _client.PutObjectAsync(request, cancellationToken);
    }

    public async Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default)
    {
        var request = new GetObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            VersionId = expected?.VersionId,
            EtagToMatch = expected?.ETag,
            ByteRange = range is { } bytes ? new ByteRange(bytes.Start, bytes.End) : null
        };

        GetObjectResponse response;
        try
        {
            response = await _client.GetObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
        {
            throw new FileOperationException(FileError.Unavailable, resourceLength: null, innerException: exception);
        }

        if ((range is { } part && (response.HttpStatusCode != HttpStatusCode.PartialContent ||
                                   response.ContentLength != part.Length ||
                                   (expected is { } total && !string.Equals(
                                       response.ContentRange,
                                       $"bytes {part.Start}-{part.End}/{total.Length}",
                                       StringComparison.Ordinal)))) ||
            (range is null && expected is { } source && response.ContentLength != source.Length))
        {
            response.Dispose();
            throw new FileOperationException(FileError.LengthMismatch);
        }

        return new StorageRead(response.ResponseStream, response);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await _client.DeleteObjectAsync(Bucket, key, cancellationToken);
    }

    public async Task PurgeAsync(string key, CancellationToken cancellationToken = default)
    {
        var request = new ListVersionsRequest { BucketName = Bucket, Prefix = key, MaxKeys = 100 };
        var page = await _client.ListVersionsAsync(request, cancellationToken);
        var versions = (page.Versions ?? []).Where(version => version.Key == key).ToArray();
        foreach (var version in versions)
        {
            if (version.VersionId is null)
                await DeleteAsync(key, cancellationToken);
            else
                await DeleteVersionAsync(key, version.VersionId, cancellationToken);
        }

        // Bound each pass even if a client overwrote staging many times. Keep metadata for the next cleanup call.
        if (page.IsTruncated == true && versions.Length == request.MaxKeys)
            throw new FileOperationException(FileError.Unavailable);
    }

    public async Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null)
    {
        return await SignCoreAsync(key, access, expiresAt, mediaType, null, cancellationToken, versionId);
    }

    public async Task<Uri> SignDownloadAsync(
        string key,
        DateTimeOffset expiresAt,
        string mediaType,
        string fileName,
        CancellationToken cancellationToken = default,
        string? versionId = null)
    {
        return await SignCoreAsync(key, ObjectLinkAccess.Read, expiresAt, mediaType, fileName, cancellationToken, versionId);
    }

    private async Task<Uri> SignCoreAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType,
        string? fileName,
        CancellationToken cancellationToken,
        string? versionId)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        if (expiresAt <= now || expiresAt > now.AddDays(7))
            throw new FileOperationException(FileError.Expired);

        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key,
            Verb = access == ObjectLinkAccess.Write ? HttpVerb.PUT : HttpVerb.GET,
            Protocol = Endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? Protocol.HTTP
                : Protocol.HTTPS,
            Expires = expiresAt.UtcDateTime,
            VersionId = versionId,
            ContentType = access == ObjectLinkAccess.Write ? mediaType : null
        };

        if (fileName is not null)
        {
            request.ResponseHeaderOverrides.ContentType = mediaType;
            request.ResponseHeaderOverrides.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileNameStar = fileName
            }.ToString();
        }

        return new Uri(await _client.GetPreSignedURLAsync(request));
    }

    private async Task DeleteVersionAsync(string key, string versionId, CancellationToken cancellationToken = default)
    {
        await _client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            VersionId = versionId
        }, cancellationToken);
    }

    public void Dispose()
    {
        if (_ownsClient)
            _client.Dispose();
    }
}