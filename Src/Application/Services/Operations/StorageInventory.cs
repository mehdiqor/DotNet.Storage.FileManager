using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class StorageInventory(
    IMetadataStore metadata,
    FileAccess access,
    StorageLocations locations,
    TimeProvider clock,
    FileLifecycleOptions lifecycle) : IStorageInventory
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
            var now = clock.GetUtcNow();
            var expiredStage = latest.Uploads.Any(batch =>
                (batch.StagingStore ?? locations.Default.Identity) == storageIdentity &&
                batch.ExpiresAt.AddMinutes(1) <= now &&
                batch.Targets.Any(target => key == UploadStaging.Key(fileId, batch.Id, target.Id)));

            var candidate = OptimizationObjectKey.Parse(key);
            var abandoned = candidate is not null &&
                IsAbandonedCandidate(latest, storageIdentity, key, candidate, now);
            var eligible = latest.State == FileLifecycle.Deleted || expiredStage || abandoned;

            if (abandoned && !dryRun && candidate is not null &&
                latest.Work.Any(work => work.Id == candidate.WorkId && work.LeaseId == candidate.LeaseToken))
            {
                var release = new ReleaseWork(fileId, Guid.NewGuid(), latest.Revision, clock.GetUtcNow(),
                    candidate.WorkId, candidate.LeaseToken, false);
                var fenced = await metadata.ApplyAsync(release, cancellationToken);
                eligible = fenced.Outcome == MetadataOutcome.Applied;
            }

            if (eligible && !dryRun)
                await storage.DeleteAsync(key, cancellationToken);

            results.Add(new InventoryEntry(key, eligible, eligible && !dryRun));
        }

        return new InventoryResult(results, next.Count > limit ? results[^1].Key : null);
    }

    private bool IsAbandonedCandidate(FileSnapshot file, string store, string key,
        OptimizationObjectKey candidate, DateTimeOffset now)
    {
        if (candidate.CreatedAtTicks > now.UtcTicks - lifecycle.CleanupGracePeriod.Ticks)
            return false;

        return !file.Versions.Any(version => version.Store == store && version.Key == key) &&
            !file.Work.Any(work => work.Id == candidate.WorkId && work.LeaseId == candidate.LeaseToken &&
                work.LeaseUntil > now);
    }
}