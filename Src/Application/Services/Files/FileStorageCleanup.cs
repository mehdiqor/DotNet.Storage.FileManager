using FileManager.Application.Interfaces;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal sealed class FileStorageCleanup(StorageLocations locations, ContentPins pins)
{
    internal async Task DeleteFileAsync(FileSnapshot file, CancellationToken ct)
    {
        foreach (var blob in file.Versions)
            await DeleteRepresentationAsync(file.Id, blob, ct);

        var representationBuckets = file.Versions.Select(blob => blob.Store);
        var stagingBuckets = file.Uploads.Select(batch => batch.StagingStore).OfType<string>();
        var bucketIds = representationBuckets
            .Concat(stagingBuckets)
            .Append(locations.Default.Identity)
            .Append(locations.Primary.Identity)
            .Distinct();

        foreach (var bucket in bucketIds)
        {
            if (locations.Find(bucket) is not { } storage)
                continue;

            if (file.Upload.IsContentAnchor)
            {
                await DeletePrefixAsync(storage, $"content/{file.Id:N}/", ct);
                continue;
            }

            await DeletePrefixAsync(storage, $"objects/{file.Id:N}/", ct);
            await DeletePrefixAsync(storage, $"staging/{file.Id:N}/", ct);
        }
    }

    internal async Task DeleteRepresentationAsync(Guid file, BlobVersion blob, CancellationToken ct)
    {
        if (blob.ContentAnchorId is { } anchor)
        {
            await pins.RemoveAsync(anchor, BlobPublisher.ContentReference(file, blob.Id), ct);
            return;
        }

        var storage = locations.Find(blob.Store) ?? throw new FileOperationException(FileError.Unavailable);
        if (blob.VersionId is { } version)
            await storage.DeleteVersionAsync(blob.Key, version, ct);
        else
            await storage.DeleteAsync(blob.Key, ct);
    }

    private static async Task DeletePrefixAsync(IObjectStorage storage, string prefix, CancellationToken ct)
    {
        var keys = new List<string>(100);
        await foreach (var entry in storage.ListAsync(prefix, ct))
        {
            keys.Add(entry.Key);
            if (keys.Count == 100)
            {
                await storage.DeleteManyAsync(keys, ct);
                keys.Clear();
            }
        }

        if (keys.Count > 0)
            await storage.DeleteManyAsync(keys, ct);
    }
}