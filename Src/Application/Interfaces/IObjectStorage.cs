using FilePorter.Application.Contracts;

namespace FilePorter.Application.Interfaces;

public interface IObjectStorage
{
    string Identity { get; }

    bool SupportsPrivateLinks { get; }

    Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null);

    Task PutAsync(
        string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default);

    Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);

    async Task PurgeAsync(string key, CancellationToken cancellationToken = default)
    {
        await DeleteAsync(key, cancellationToken);
    }

    Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null);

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