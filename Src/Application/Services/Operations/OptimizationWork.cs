using FileManager.Application.Services.Files;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class OptimizationWork(IMetadataStore metadata, FileLifecycleOptions lifecycle, TimeProvider clock)
{
    internal async Task<OptimizationLease?> ClaimAsync(
        FileSnapshot file, Guid blobId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var workId = VerifiedObjectTransfer.StableId($"optimize/{file.Id:N}/{blobId:N}");
        if (file.Work.All(work => work.Id != workId))
        {
            var schedule = new ScheduleWork(file.Id, Guid.NewGuid(), file.Revision, now,
                workId, MetadataWorkKind.Optimize, now);
            var scheduled = await metadata.ApplyAsync(schedule, cancellationToken);
            if (scheduled.Outcome != MetadataOutcome.Applied)
                return null;

            file = await metadata.FindAsync(file.Id, cancellationToken)
                ?? throw new FileOperationException(FileError.NotFound);
        }

        var token = Guid.NewGuid();
        var claim = new ClaimWork(file.Id, Guid.NewGuid(), file.Revision, now, workId, token,
            now.Add(timeout).AddSeconds(30));
        var result = await metadata.ApplyAsync(claim, cancellationToken);
        return result.Outcome == MetadataOutcome.Applied ? new OptimizationLease(workId, token, now) : null;
    }

    internal async Task<bool> PublishAsync(FileSnapshot file, RepresentationSlot slot, Guid originalId,
        BlobVersion candidate, OptimizationLease lease, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var latest = await metadata.FindAsync(file.Id, cancellationToken);
        if (latest is null || latest.GetRepresentation(slot)?.Id != originalId ||
            latest.Upload.OwnerScope != file.Upload.OwnerScope)
            return false;

        var publish = new PublishStoredRepresentation(file.Id, candidate.Id, latest.Revision, now, slot,
            originalId, candidate with { VerifiedAt = now }, false, lease.WorkId, lease.Token,
            now.Add(lifecycle.CleanupGracePeriod));
        var result = await metadata.ApplyAsync(publish, cancellationToken);
        return result.Outcome == MetadataOutcome.Applied;
    }

    internal async Task ReleaseAsync(Guid fileId, OptimizationLease lease, CancellationToken cancellationToken)
    {
        var latest = await metadata.FindAsync(fileId, cancellationToken);
        if (latest is null || !latest.Work.Any(work => work.Id == lease.WorkId && work.LeaseId == lease.Token))
            return;

        var release = new ReleaseWork(fileId, Guid.NewGuid(), latest.Revision, clock.GetUtcNow(),
            lease.WorkId, lease.Token, true);
        await metadata.ApplyAsync(release, cancellationToken);
    }
}