using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using FileManager.Application.Interfaces;
using FileManager.Domain.Exceptions;
using FileManager.Persistence;
using FileManager.Uploads;

namespace FileManager.Files;

internal sealed class FileCleanup(IMetadataStore metadata, IObjectStorage storage,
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
            file.Versions.Any(blob => blob.Store != storage.Identity))
            return false;

        var lease = Guid.NewGuid();
        var claimed = await metadata.ApplyAsync(new ClaimWork(file.Id, Guid.NewGuid(), file.Revision, now,
            work.Id, lease, now.Add(options.CleanupLease)), ct);
        if (claimed.Outcome != MetadataOutcome.Applied || claimed.Revision is not { } revision)
            return false;

        _logger.LogInformation("Cleaning up file {FileId}", file.Id);
        foreach (var blob in file.Versions)
        {
            if (blob.ContentAnchorId is { } anchor)
                await RemovePinAsync(anchor, BlobPublisher.ContentReference(file.Id, blob.Id), ct);
            else if (blob.VersionId is { } version)
                await storage.DeleteVersionAsync(blob.Key, version, ct);
            else
                await storage.DeleteAsync(blob.Key, ct);
        }

        if (file.Upload.IsContentAnchor)
        {
            await DeletePrefixAsync($"content/{file.Id:N}/", ct);
        }
        else
        {
            await DeletePrefixAsync($"objects/{file.Id:N}/", ct);
            await DeletePrefixAsync($"staging/{file.Id:N}/", ct);
        }

        var completed = await metadata.ApplyAsync(new ReleaseWork(file.Id, Guid.NewGuid(), revision,
            clock.GetUtcNow(), work.Id, lease, true), ct);
        if (completed.Outcome != MetadataOutcome.Applied)
            return false;

        _logger.LogInformation("Cleaned up file {FileId}", file.Id);
        return true;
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

    private async Task DeletePrefixAsync(string prefix, CancellationToken ct)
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