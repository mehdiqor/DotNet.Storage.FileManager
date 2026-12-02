using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileCleanup(IMetadataStore metadata, StorageLocations locations,
    FileLifecycleOptions options, TimeProvider clock, ILogger<FileCleanup>? logger = null)
{
    private readonly ILogger<FileCleanup> _logger = logger ?? NullLogger<FileCleanup>.Instance;

    internal async Task<FileCleanupResult> ProcessAsync(string scope, Guid? after, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var files = await metadata.ListScopeAsync(scope, after, limit, ct);
        var anchorScope = BlobPublisher.AnchorScope(scope);
        var anchors = await metadata.ListScopeAsync(anchorScope, after, limit, ct);
        var page = files.Concat(anchors).OrderBy(file => file.Id).Take(limit).ToArray();
        var deleted = 0;
        foreach (var candidate in page)
        {
            if (candidate.Upload.OwnerScope != (candidate.Upload.IsContentAnchor ? anchorScope : scope))
                continue;

            var file = candidate;
            if (file.Upload.IsContentAnchor && file.State == FileLifecycle.Available)
                file = await ReconcilePinsAsync(file, ct);

            var now = clock.GetUtcNow();
            if ((file.Upload.IsContentAnchor && file.State == FileLifecycle.Available && file.References.IsEmpty) ||
                (!file.Upload.IsContentAnchor && file.State == FileLifecycle.Pending && file.Upload.ExpiresAt <= now))
            {
                await FileMaintenance.RequestAsync(metadata, file, options.CleanupGracePeriod, clock, ct);
                continue;
            }

            if (file.State == FileLifecycle.Available)
                await RetireAsync(file, ct);
            if (file.State == FileLifecycle.Deleting && await DeleteBytesAsync(file, ct))
                deleted++;
        }

        return new(deleted, page.Length == limit ? page[^1].Id : null);
    }

    private async Task<FileSnapshot> ReconcilePinsAsync(FileSnapshot anchor, CancellationToken ct)
    {
        foreach (var reference in anchor.References)
        {
            if (reference.Kind != BlobPublisher.ContentReferenceKind ||
                !Guid.TryParseExact(reference.RecordId, "N", out var fileId) ||
                !Guid.TryParseExact(reference.Slot, "N", out var targetId))
                continue;

            var owner = await metadata.FindAsync(fileId, ct);
            if (owner is null || owner.State is FileLifecycle.Deleting or FileLifecycle.Deleted ||
                (owner.Versions.All(blob => blob.Id != targetId || blob.ContentAnchorId != anchor.Id) &&
                 !HasActiveTarget(owner, targetId, clock.GetUtcNow())))
                await RemovePinAsync(anchor.Id, reference, ct);
        }

        return await metadata.FindAsync(anchor.Id, ct) ?? anchor;
    }

    private async Task<bool> DeleteBytesAsync(FileSnapshot file, CancellationToken ct)
    {
        var work = file.Work.FirstOrDefault(value => value.Kind == MetadataWorkKind.Cleanup);
        var now = clock.GetUtcNow();
        if (work is null || work.NotBefore > now || work.LeaseUntil > now ||
            file.Versions.Any(blob => locations.Find(blob.Store) is null) ||
            file.Uploads.Any(batch => batch.StagingStore is { } location && locations.Find(location) is null))
            return false;

        var lease = Guid.NewGuid();
        var claimed = await metadata.ApplyAsync(new ClaimWork(file.Id, Guid.NewGuid(), file.Revision, now,
            work.Id, lease, now.Add(options.CleanupLease)), ct);
        if (claimed.Outcome != MetadataOutcome.Applied || claimed.Revision is not { } revision)
            return false;

        _logger.LogInformation("Cleaning up file {FileId}", file.Id);
        foreach (var blob in file.Versions)
            await DeleteRepresentationAsync(file.Id, blob, ct);

        var bucketIds = file.Versions.Select(blob => blob.Store).Concat(file.Uploads.Select(batch => batch.StagingStore).OfType<string>())
            .Append(locations.Default.Identity).Append(locations.Primary.Identity).Distinct();
        foreach (var bucket in bucketIds)
        {
            if (locations.Find(bucket) is not { } storage)
                continue;
            if (file.Upload.IsContentAnchor)
            {
                await DeletePrefixAsync(storage, $"content/{file.Id:N}/", ct);
            }
            else
            {
                await DeletePrefixAsync(storage, $"objects/{file.Id:N}/", ct);
                await DeletePrefixAsync(storage, $"staging/{file.Id:N}/", ct);
            }
        }

        var completed = await metadata.ApplyAsync(new ReleaseWork(file.Id, Guid.NewGuid(), revision,
            clock.GetUtcNow(), work.Id, lease, true), ct);
        if (completed.Outcome != MetadataOutcome.Applied)
            return false;

        OperationMetrics.Cleanup.Add(1);
        _logger.LogInformation("Cleaned up file {FileId}", file.Id);
        return true;
    }

    private async Task RetireAsync(FileSnapshot file, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = file.Work.FirstOrDefault(work => work.Kind == MetadataWorkKind.RetireRepresentation &&
            work.NotBefore <= now && !(work.LeaseUntil > now));
        if (due?.TargetBlob is not { } target ||
            file.Versions.FirstOrDefault(blob => blob.Id == target) is not { } version || locations.Find(version.Store) is null)
            return;

        var lease = Guid.NewGuid();
        var claimed = await metadata.ApplyAsync(new ClaimWork(file.Id, Guid.NewGuid(), file.Revision, now,
            due.Id, lease, now.Add(options.CleanupLease)), ct);
        if (claimed.Outcome != MetadataOutcome.Applied)
            return;

        var latest = await metadata.FindAsync(file.Id, ct);
        now = clock.GetUtcNow();
        if (latest?.State != FileLifecycle.Available || latest.ActiveBlobId == target || latest.ThumbnailBlobId == target ||
            !latest.Work.Any(work => work.Id == due.Id && work.LeaseId == lease && work.LeaseUntil > now))
            return;

        await DeleteRepresentationAsync(file.Id, version, ct);
        var finished = await metadata.ApplyAsync(new FinishRetirement(file.Id, Guid.NewGuid(), latest.Revision, clock.GetUtcNow(),
            due.Id, lease), ct);
        if (finished.Outcome == MetadataOutcome.Applied)
            OperationMetrics.Cleanup.Add(1);
    }

    private async Task DeleteRepresentationAsync(Guid file, BlobVersion blob, CancellationToken ct)
    {
        if (blob.ContentAnchorId is { } anchor)
        {
            await RemovePinAsync(anchor, BlobPublisher.ContentReference(file, blob.Id), ct);
        }
        else
        {
            var storage = locations.Find(blob.Store) ?? throw new FileOperationException(FileError.Unavailable);
            if (blob.VersionId is { } version)
                await storage.DeleteVersionAsync(blob.Key, version, ct);
            else
                await storage.DeleteAsync(blob.Key, ct);
        }
    }

    private async Task RemovePinAsync(Guid id, HostReference reference, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var anchor = await metadata.FindAsync(id, ct);
            if (anchor is null || !anchor.References.Contains(reference))
                return;

            var result = await metadata.ApplyAsync(new RemoveReference(id, Guid.NewGuid(), anchor.Revision,
                clock.GetUtcNow(), reference), ct);
            if (result.Outcome == MetadataOutcome.Applied)
                return;
        }

        throw new FileOperationException(FileError.Conflict);
    }

    private async Task DeletePrefixAsync(IObjectStorage storage, string prefix, CancellationToken ct)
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

    private static bool HasActiveTarget(FileSnapshot file, Guid targetId, DateTimeOffset now) =>
        file.Uploads.Any(batch => batch.ExpiresAt > now &&
            batch.Targets.Any(target => target.Id == targetId && target.PublishedBlobId is null));
}