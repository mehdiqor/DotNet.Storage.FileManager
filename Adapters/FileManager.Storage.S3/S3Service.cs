using System.Net;
using System.Runtime.CompilerServices;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FileManager.Application.DTOs;
using FileManager.Application.Interfaces;
using FileManager.Common.Options;
using FileManager.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace FileManager.Infrastructure.Services;

/// <summary>Streaming implementation of the S3 protocol, including compatible gateways.</summary>
public sealed class S3Service : IObjectStorage, IDisposable
{
    private readonly S3Options _options;
    private readonly IAmazonS3 _client;

    public S3Service(IOptions<S3Options> options)
    {
        _options = options.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.BucketName);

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

        if (string.IsNullOrEmpty(_options.AccessKey) != string.IsNullOrEmpty(_options.SecretKey))
            throw new ArgumentException("Supply both S3 credentials or use the AWS credential chain.", nameof(options));

        _client = string.IsNullOrEmpty(_options.AccessKey)
            ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(_options.AccessKey, _options.SecretKey), config);
    }

    private string Bucket => _options.BucketName;
    public string Identity => _options.StoreIdentity ??
        $"s3:{(_options.ServiceUrl.Length == 0 ? "aws" : _options.ServiceUrl.TrimEnd('/'))}/{Bucket}";
    public bool SupportsPrivateLinks => true;

    public async Task EnsureBucketAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = Bucket }, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.ErrorCode == "BucketAlreadyOwnedByYou")
        {
        }
    }

    public async Task<bool> HealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket, MaxKeys = 1 },
                cancellationToken);
            return true;
        }
        catch (AmazonServiceException)
        {
            return false;
        }
        catch (AmazonClientException)
        {
            return false;
        }
    }

    public async Task<StoredObject?> StatAsync(string key, CancellationToken cancellationToken = default, string? versionId = null)
    {
        try
        {
            var result = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = Bucket, Key = key, VersionId = versionId
            }, cancellationToken);
            return new(result.ContentLength, result.ETag, result.VersionId, result.Headers.ContentType);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task PutAsync(string key, Stream content, long length, string mediaType,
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

    public async Task<StorageRead> OpenAsync(string key, ObjectRange? range = null, StoredObject? expected = null,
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
            throw new FileOperationException(FileError.Unavailable);
        }

        if ((range is { } part && (response.HttpStatusCode != HttpStatusCode.PartialContent ||
                                   response.ContentLength != part.Length ||
                                   (expected is { } total && !string.Equals(response.ContentRange,
                                       $"bytes {part.Start}-{part.End}/{total.Length}", StringComparison.Ordinal)))) ||
            (range is null && expected is { } source && response.ContentLength != source.Length))
        {
            response.Dispose();
            throw new FileOperationException(FileError.LengthMismatch);
        }

        return new StorageRead(response.ResponseStream, response);
    }

    public async Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        await _client.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = Bucket, SourceKey = sourceKey, DestinationBucket = Bucket, DestinationKey = destinationKey
        }, cancellationToken);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await _client.DeleteObjectAsync(Bucket, key, cancellationToken);
    }

    public async Task DeleteManyAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        foreach (var group in keys.Chunk(1000))
        {
            var response = await _client.DeleteObjectsAsync(new DeleteObjectsRequest
            {
                BucketName = Bucket, Objects = group.Select(key => new KeyVersion { Key = key }).ToList()
            }, cancellationToken);
            if (response.DeleteErrors is { Count: > 0 })
                throw new FileOperationException(FileError.Unavailable);
        }
    }

    public async IAsyncEnumerable<ObjectEntry> ListAsync(string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? cursor = null;
        do
        {
            var page = await _client.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = Bucket, Prefix = prefix, ContinuationToken = cursor
            }, cancellationToken);
            foreach (var entry in page.S3Objects ?? [])
                yield return new(entry.Key, entry.Size.GetValueOrDefault());

            cursor = page.NextContinuationToken;
        }
        while (cursor is not null);
    }

    public async Task<Uri> SignAsync(string key, ObjectLinkAccess access, DateTimeOffset expiresAt,
        string? mediaType = null, CancellationToken cancellationToken = default, string? versionId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        if (expiresAt <= now || expiresAt > now.AddDays(7))
            throw new FileOperationException(FileError.Expired);

        var url = await _client.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key,
            Verb = access == ObjectLinkAccess.Write ? HttpVerb.PUT : HttpVerb.GET,
            Protocol = _options.ServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? Protocol.HTTP
                : Protocol.HTTPS,
            Expires = expiresAt.UtcDateTime,
            VersionId = versionId,
            ContentType = mediaType
        });
        return new Uri(url);
    }

    public async Task DeleteVersionAsync(string key, string versionId, CancellationToken cancellationToken = default)
    {
        await _client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = Bucket, Key = key, VersionId = versionId
        }, cancellationToken);
    }

    public void Dispose() => _client.Dispose();
}