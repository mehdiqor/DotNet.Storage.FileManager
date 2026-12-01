using Microsoft.Extensions.Logging;
using FileManager.Domain.Exceptions;
using FileManager.Files;
using FileManager.Persistence;
using FileManager.Scanning;

namespace FileManager.Operations;

/// <summary>Persist MigrationId and the returned cursor when running a migration across multiple pages.</summary>
public sealed record StorageMigrationRequest(Guid MigrationId, string Source, string Destination, bool DryRun = true,
    bool RetireSource = false, Guid? After = null, int Limit = 100, long MaximumBytes = 512L * 1024 * 1024);

public enum MigrationOutcome { Planned, Migrated, Conflict, VerificationFailed, SourceUnavailable, TooLarge }

public sealed record ObjectMigrationResult(Guid FileId, RepresentationSlot Slot, Guid SourceBlobId, MigrationOutcome Outcome);
public sealed record StorageMigrationPage(Guid? Cursor, IReadOnlyList<ObjectMigrationResult> Objects);

public interface IStorageMigration
{
    Task<StorageMigrationPage> RunAsync(FileActor actor, StorageMigrationRequest request, CancellationToken cancellationToken = default);
}

internal sealed class StorageMigration(IMetadataStore metadata, StorageLocations locations, VerifiedObjectTransfer transfer,
    ScanState scans, FileAccess access, FileLifecycleOptions lifecycle, TimeProvider clock, ILogger<StorageMigration>? logger = null) : IStorageMigration
{
    public async Task<StorageMigrationPage> RunAsync(FileActor actor, StorageMigrationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.MigrationId == Guid.Empty || request.Limit is < 1 or > 1000 || request.MaximumBytes <= 0 ||
            request.Source == request.Destination)
            throw new FileOperationException(FileError.InvalidRequest);

        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var source = locations.Find(request.Source) ?? throw new FileOperationException(FileError.Unavailable);
        var destination = locations.Find(request.Destination) ?? throw new FileOperationException(FileError.Unavailable);
        var page = await metadata.ListScopeAsync(actor.OwnerScope, request.After, request.Limit, cancellationToken);
        var results = new List<ObjectMigrationResult>();
        foreach (var file in page)
        {
            if (file.State != FileLifecycle.Available || file.Upload.IsContentAnchor)
                continue;

            foreach (var slot in new[] { RepresentationSlot.Main, RepresentationSlot.Thumbnail })
            {
                var before = await metadata.FindAsync(file.Id, cancellationToken);
                if (before is null || before.Upload.OwnerScope != actor.OwnerScope || before.State != FileLifecycle.Available ||
                    before.GetRepresentation(slot) is not { } blob || blob.Store != source.Identity ||
                    !await access.AllowsAsync(actor, FilePermission.Maintain, before.Upload.OwnerScope,
                        before.Id, before.Upload.Purpose, cancellationToken))
                    continue;

                var outcome = blob.Length > request.MaximumBytes ? MigrationOutcome.TooLarge : MigrationOutcome.Planned;
                if (outcome == MigrationOutcome.Planned && !request.DryRun)
                {
                    try
                    {
                        using var activity = OperationMetrics.Traces.StartActivity("file.migrate");
                        var scan = await scans.ResolveAsync(blob, cancellationToken);
                        if (scan?.Verdict is Application.DTOs.ScanVerdict.Pending or Application.DTOs.ScanVerdict.Unscanned)
                        {
                            results.Add(new(file.Id, slot, blob.Id, MigrationOutcome.SourceUnavailable));
                            continue;
                        }

                        await using var bytes = await transfer.ReadAsync(source, blob, request.MaximumBytes, cancellationToken);
                        var id = VerifiedObjectTransfer.StableId(
                            $"{request.MigrationId:N}/{file.Id:N}/{blob.Id:N}/{slot}/{destination.Identity}");
                        var key = $"objects/{file.Id:N}/migration/{id:N}";
                        var saved = await transfer.WriteAsync(destination, key, blob.ContentType, bytes, cancellationToken);
                        var now = clock.GetUtcNow();
                        var copied = blob with
                        {
                            Id = id, Store = destination.Identity, Key = key, ContentAnchorId = null, Scan = scan,
                            VersionId = saved.VersionId, ETag = saved.ETag, VerifiedAt = now
                        };
                        var switched = await metadata.ApplyAsync(new PublishStoredRepresentation(file.Id, id, before.Revision,
                            now, slot, blob.Id, copied, true,
                            RetireAfter: request.RetireSource ? now.Add(lifecycle.CleanupGracePeriod) : null), cancellationToken);
                        outcome = switched.Outcome == MetadataOutcome.Applied ? MigrationOutcome.Migrated : MigrationOutcome.Conflict;
                    }
                    catch (FileOperationException exception) when (exception.Code is FileError.DigestMismatch or FileError.LengthMismatch)
                    {
                        outcome = MigrationOutcome.VerificationFailed;
                    }
                    catch (FileOperationException exception) when (exception.Code is FileError.Unavailable or FileError.TooLarge)
                    {
                        outcome = exception.Code == FileError.TooLarge ? MigrationOutcome.TooLarge : MigrationOutcome.SourceUnavailable;
                    }
                }

                OperationMetrics.Migration.Add(1, new KeyValuePair<string, object?>("outcome", outcome.ToString()));
                logger?.LogInformation("Storage migration evaluated file {FileId}, slot {Slot}, outcome {Outcome}",
                    file.Id, slot, outcome);
                results.Add(new(file.Id, slot, blob.Id, outcome));
            }
        }

        return new(page.Count == request.Limit ? page[^1].Id : null, results);
    }
}