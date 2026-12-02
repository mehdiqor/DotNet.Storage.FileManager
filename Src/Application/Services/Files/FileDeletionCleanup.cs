using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileDeletionCleanup(
    IMetadataStore metadata,
    StorageLocations locations,
    FileStorageCleanup storageCleanup,
    FileLifecycleOptions options,
    TimeProvider clock,
    ILogger<FileCleanup>? logger = null)
{
    private readonly ILogger<FileCleanup> _logger = logger ?? NullLogger<FileCleanup>.Instance;

    internal async Task<bool> RunAsync(FileSnapshot file, CancellationToken ct)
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
        await storageCleanup.DeleteFileAsync(file, ct);

        var completed = await metadata.ApplyAsync(new ReleaseWork(file.Id, Guid.NewGuid(), revision,
            clock.GetUtcNow(), work.Id, lease, true), ct);
        if (completed.Outcome != MetadataOutcome.Applied)
            return false;

        OperationMetrics.Cleanup.Add(1);
        _logger.LogInformation("Cleaned up file {FileId}", file.Id);
        return true;
    }
}