using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal sealed class RepresentationRetirement(
    IMetadataStore metadata,
    StorageLocations locations,
    FileStorageCleanup storageCleanup,
    FileLifecycleOptions options,
    TimeProvider clock)
{
    internal async Task RunAsync(FileSnapshot file, CancellationToken ct)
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

        await storageCleanup.DeleteRepresentationAsync(file.Id, version, ct);
        var finished = await metadata.ApplyAsync(new FinishRetirement(file.Id, Guid.NewGuid(), latest.Revision, clock.GetUtcNow(),
            due.Id, lease), ct);
        if (finished.Outcome == MetadataOutcome.Applied)
            OperationMetrics.Cleanup.Add(1);
    }
}