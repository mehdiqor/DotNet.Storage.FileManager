using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Infrastructure.Services;

internal sealed class GuardedObjectStorage(IServiceProvider services) : IObjectStorage
{
    private const FileError Failure = FileError.StorageProviderFailure;
    private IObjectStorage? _storage;

    private IObjectStorage Storage => _storage ??= services.GetService<IObjectStorage>()
        ?? throw new FilePorterConfigurationException("Register a storage provider before using FilePorter.");

    public string Identity => ProviderErrors.Run(Failure, () => Storage.Identity);
    public bool SupportsPrivateLinks => ProviderErrors.Run(Failure, () => Storage.SupportsPrivateLinks);

    public async Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await ProviderErrors.RunAsync(Failure, () => Storage.StatAsync(key, cancellationToken, versionId));

    public async Task PutAsync(
        string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default) =>
        await ProviderErrors.RunAsync(Failure, () => Storage.PutAsync(key, content, length, mediaType, cancellationToken));

    public async Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default)
    {
        var read = await ProviderErrors.RunAsync(Failure, () => Storage.OpenAsync(key, range, expected, cancellationToken));
        return read.WithProviderErrorHandling();
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default) =>
        await ProviderErrors.RunAsync(Failure, () => Storage.DeleteAsync(key, cancellationToken));

    public async Task PurgeAsync(string key, CancellationToken cancellationToken = default) =>
        await ProviderErrors.RunAsync(Failure, () => Storage.PurgeAsync(key, cancellationToken));

    public async Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await ProviderErrors.RunAsync(
            Failure,
            () => Storage.SignAsync(key, access, expiresAt, mediaType, cancellationToken, versionId));

    public async Task<Uri> SignDownloadAsync(
        string key,
        DateTimeOffset expiresAt,
        string mediaType,
        string fileName,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await ProviderErrors.RunAsync(
            Failure,
            () => Storage.SignDownloadAsync(key, expiresAt, mediaType, fileName, cancellationToken, versionId));
}