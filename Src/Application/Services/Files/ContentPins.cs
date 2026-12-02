using FileManager.Application.Services.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal sealed class ContentPins(IMetadataStore metadata, TimeProvider clock)
{
    internal async Task<FileSnapshot> ReconcileAsync(FileSnapshot anchor, CancellationToken ct)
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
                await RemoveAsync(anchor.Id, reference, ct);
        }

        return await metadata.FindAsync(anchor.Id, ct) ?? anchor;
    }

    internal async Task RemoveAsync(Guid id, HostReference reference, CancellationToken ct)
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

    private static bool HasActiveTarget(FileSnapshot file, Guid targetId, DateTimeOffset now) =>
        file.Uploads.Any(batch => batch.ExpiresAt > now &&
            batch.Targets.Any(target => target.Id == targetId && target.PublishedBlobId is null));
}