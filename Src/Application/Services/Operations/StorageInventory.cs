using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class StorageInventory(IMetadataStore metadata, FileAccess access, StorageLocations locations, TimeProvider clock, Files.FileLifecycleOptions lifecycle)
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
            var abandonedCandidate = IsAbandonedCandidate(latest, storageIdentity, key, clock.GetUtcNow());
            var eligible = latest.State == FileLifecycle.Deleted || expiredStage || abandonedCandidate;
            if (abandonedCandidate && !dryRun && TryReadCandidate(key, out var workId, out var lease, out _) &&
                latest.Work.Any(work => work.Id == workId && work.LeaseId == lease))
            {
                var fenced = await metadata.ApplyAsync(new ReleaseWork(fileId, Guid.NewGuid(), latest.Revision,
                    clock.GetUtcNow(), workId, lease, false), cancellationToken);
                eligible = fenced.Outcome == MetadataOutcome.Applied;
            }

            if (eligible && !dryRun)
                await storage.DeleteAsync(key, cancellationToken);

            results.Add(new(key, eligible, eligible && !dryRun));
        }

        return new(results, next.Count > limit ? results[^1].Key : null);
    }
    private bool IsAbandonedCandidate(FileSnapshot file, string store, string key, DateTimeOffset now)
    {
        if (!TryReadCandidate(key, out var workId, out var lease, out var created) ||
            created > now.UtcTicks - lifecycle.CleanupGracePeriod.Ticks)
            return false;

        return !file.Versions.Any(version => version.Store == store && version.Key == key) &&
            !file.Work.Any(work => work.Id == workId && work.LeaseId == lease && work.LeaseUntil > now);
    }

    private static bool TryReadCandidate(string key, out Guid workId, out Guid lease, out long created)
    {
        workId = default;
        lease = default;
        created = default;
        var parts = key.Split('/');
        return parts.Length == 7 && parts[0] == "objects" && parts[2] == "optimized" &&
            Guid.TryParseExact(parts[3], "N", out workId) &&
            Guid.TryParseExact(parts[4], "N", out lease) &&
            long.TryParse(parts[5], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out created);
    }

}