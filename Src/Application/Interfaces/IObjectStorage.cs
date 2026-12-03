using FilePorter.Application.Contracts;

namespace FilePorter.Application.Interfaces;

/// <summary>Private object storage scoped to a single bucket or namespace.</summary>
public interface IObjectStorage
{
    /// <summary>A stable host-configured identity for the physical bucket or namespace.</summary>
    string Identity { get; }

    bool SupportsPrivateLinks { get; }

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

    /// <summary>Opens a streaming response. If supplied, enforce the expected object version and ETag.
    /// The caller must dispose the returned value.</summary>
    Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Removes all versions for an exact, SDK-owned key.</summary>
    async Task PurgeAsync(string key, CancellationToken cancellationToken = default) =>
        await DeleteAsync(key, cancellationToken);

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
            key,
            ObjectLinkAccess.Read,
            expiresAt,
            cancellationToken: cancellationToken,
            versionId: versionId);
}