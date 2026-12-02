using FileManager.Application.Contracts;

namespace FileManager.Application.Interfaces;

/// <summary>Private object storage scoped to a single bucket or namespace.</summary>
public interface IObjectStorage
{
    /// <summary>A stable host-configured identity for the physical bucket or namespace.</summary>
    string Identity { get; }

    bool SupportsPrivateLinks { get; }

    Task EnsureBucketAsync(
        CancellationToken cancellationToken = default);

    Task<bool> HealthAsync(
        CancellationToken cancellationToken = default);

    Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null);

    /// <summary>Writes an object from the stream's current position. The caller retains stream ownership.</summary>
    Task PutAsync(
        string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a streaming response. The caller must dispose the returned value.</summary>
    Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default);

    Task CopyAsync(
        string sourceKey,
        string destinationKey,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string key,
        CancellationToken cancellationToken = default);

    Task DeleteManyAsync(
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ObjectEntry> ListAsync(
        string prefix,
        CancellationToken cancellationToken = default);

    /// <summary>Issues a private link with a provider-enforced lifetime, if supported.</summary>
    Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null);

    /// <summary>Issues a private download link, with download headers when the provider supports them.</summary>
    async Task<Uri> SignDownloadAsync(
        string key,
        DateTimeOffset expiresAt,
        string mediaType,
        string fileName,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await SignAsync(
            key, ObjectLinkAccess.Read, expiresAt, cancellationToken: cancellationToken, versionId: versionId);

    /// <summary>Removes the exact verified object version when the provider versioned it.</summary>
    Task DeleteVersionAsync(
        string key,
        string versionId,
        CancellationToken cancellationToken = default);
}