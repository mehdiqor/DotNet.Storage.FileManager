using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class StorageMigrationCopy(
    IMetadataStore metadata,
    VerifiedObjectTransfer transfer,
    ScanState scans,
    FileLifecycleOptions lifecycle,
    TimeProvider clock)
{
    internal async Task<MigrationOutcome> RunAsync(FileSnapshot file, RepresentationSlot slot, BlobVersion blob,
        IObjectStorage source, IObjectStorage destination, StorageMigrationRequest request,
        CancellationToken cancellationToken)
    {
        using var activity = OperationMetrics.Traces.StartActivity("file.migrate");
        activity?.SetTag("file.id", file.Id);

        try
        {
            var scan = await scans.ResolveAsync(blob, cancellationToken);
            if (scan?.Verdict is ScanVerdict.Pending or ScanVerdict.Unscanned)
                return MigrationOutcome.SourceUnavailable;

            await using var bytes = await transfer.ReadAsync(source, blob, request.MaximumBytes, cancellationToken);
            var id = VerifiedObjectTransfer.StableId(
                $"{request.MigrationId:N}/{file.Id:N}/{blob.Id:N}/{slot}/{destination.Identity}");
            var key = $"objects/{file.Id:N}/migration/{id:N}";
            var saved = await transfer.WriteAsync(destination, key, blob.ContentType, bytes, cancellationToken);

            var now = clock.GetUtcNow();
            var copied = blob with
            {
                Id = id,
                Store = destination.Identity,
                Key = key,
                ContentAnchorId = null,
                Scan = scan,
                VersionId = saved.VersionId,
                ETag = saved.ETag,
                VerifiedAt = now
            };
            var retireAfter = request.RetireSource ? now.Add(lifecycle.CleanupGracePeriod) : (DateTimeOffset?)null;
            var publish = new PublishStoredRepresentation(file.Id, id, file.Revision, now, slot, blob.Id, copied,
                true, RetireAfter: retireAfter);
            var switched = await metadata.ApplyAsync(publish, cancellationToken);
            return switched.Outcome == MetadataOutcome.Applied ? MigrationOutcome.Migrated : MigrationOutcome.Conflict;
        }
        catch (FileOperationException exception) when (exception.Code is FileError.DigestMismatch or FileError.LengthMismatch)
        {
            return MigrationOutcome.VerificationFailed;
        }
        catch (FileOperationException exception) when (exception.Code == FileError.TooLarge)
        {
            return MigrationOutcome.TooLarge;
        }
        catch (FileOperationException exception) when (exception.Code == FileError.Unavailable)
        {
            return MigrationOutcome.SourceUnavailable;
        }
    }
}