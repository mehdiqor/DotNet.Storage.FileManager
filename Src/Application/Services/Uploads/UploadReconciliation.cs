using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Uploads;

internal sealed class UploadReconciliation(
    IMetadataStore metadata,
    FileAccess access,
    UploadStaging staging,
    UploadTargetPublisher publisher,
    TimeProvider clock)
{
    internal async Task<UploadReconciliationResult> ReconcileAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var files = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var completed = 0;

        foreach (var file in files)
        {
            if (file.Upload.IsContentAnchor || file.Upload.OwnerScope != actor.OwnerScope)
                continue;

            foreach (var batch in file.Uploads)
                completed += await ReconcileBatchAsync(file, batch, cancellationToken);
        }

        return new UploadReconciliationResult(completed, files.Count == limit ? files[^1].Id : null);
    }

    private async Task<int> ReconcileBatchAsync(
        FileSnapshot file, UploadBatch batch, CancellationToken cancellationToken)
    {
        var completed = 0;
        foreach (var target in batch.Targets)
        {
            var now = clock.GetUtcNow();
            if (batch.ExpiresAt.AddMinutes(1) <= now)
            {
                var key = UploadStaging.Key(file.Id, batch.Id, target.Id);
                await staging.Resolve(batch).DeleteAsync(key, cancellationToken);
                continue;
            }

            if (batch.Canceled || batch.ExpiresAt <= now || target.PublishedBlobId is not null ||
                file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
                continue;

            try
            {
                await publisher.CompleteTargetAsync(file, batch.Id, target.Id, null, cancellationToken);
                completed++;
            }
            catch (FileOperationException exception) when (exception.Code is FileError.Unavailable or
                FileError.LengthMismatch or FileError.DigestMismatch or FileError.SignatureMismatch or
                FileError.InvalidUpload or FileError.TooLarge or FileError.Expired or FileError.Conflict)
            {
                // A later upload can replace the staged object before expiry.
            }
        }

        return completed;
    }
}