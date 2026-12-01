using FileManager.Domain.Exceptions;
using FileManager.Persistence;

namespace FileManager.Operations;

public sealed record InventoryEntry(string Key, bool EligibleForRemoval, bool Removed);
public sealed record InventoryResult(IReadOnlyList<InventoryEntry> Objects, string? Cursor);

public interface IStorageInventory
{
    string GetAreaIdentity(StorageArea area);
    Task<bool> HealthAsync(string storageIdentity, CancellationToken cancellationToken = default);
    Task<InventoryResult> ReconcileAsync(FileActor actor, Guid fileId, string storageIdentity, string? after = null,
        int limit = 100, bool dryRun = true, CancellationToken cancellationToken = default);
}

internal sealed class StorageInventory(IMetadataStore metadata, FileAccess access, StorageLocations locations, TimeProvider clock)
    : IStorageInventory
{
    public string GetAreaIdentity(StorageArea area) => locations.For(area).Identity;

    public async Task<bool> HealthAsync(string storageIdentity, CancellationToken cancellationToken = default) =>
        locations.Find(storageIdentity) is { } storage && await storage.HealthAsync(cancellationToken);

    public async Task<InventoryResult> ReconcileAsync(FileActor actor, Guid fileId, string storageIdentity, string? after = null,
        int limit = 100, bool dryRun = true, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Maintain, cancellationToken);
        var storage = locations.Find(storageIdentity) ?? throw new FileOperationException(FileError.Unavailable);
        var next = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var prefix in new[] { $"objects/{file.Id:N}/", $"staging/{file.Id:N}/" })
        {
            await foreach (var item in storage.ListAsync(prefix, cancellationToken))
            {
                if (after is not null && string.CompareOrdinal(item.Key, after) <= 0)
                    continue;

                next.Add(item.Key);
                if (next.Count > limit + 1 && next.Max is { } largest)
                    next.Remove(largest);
            }
        }

        var results = new List<InventoryEntry>(limit);
        foreach (var key in next.Take(limit))
        {
            var latest = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Maintain, cancellationToken);
            var expiredStage = latest.Uploads.Any(batch =>
                (batch.StagingStore ?? locations.Default.Identity) == storageIdentity &&
                batch.ExpiresAt.AddMinutes(1) <= clock.GetUtcNow() && batch.Targets.Any(target => key == $"staging/{fileId:N}/{batch.Id:N}/{target.Id:N}"));
            var eligible = latest.State == FileLifecycle.Deleted || expiredStage;
            if (eligible && !dryRun)
                await storage.DeleteAsync(key, cancellationToken);

            results.Add(new(key, eligible, eligible && !dryRun));
        }

        return new(results, next.Count > limit ? results[^1].Key : null);
    }
}