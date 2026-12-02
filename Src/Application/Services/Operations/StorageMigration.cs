using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;

namespace FileManager.Application.Services.Operations;

internal sealed class StorageMigration(
    IMetadataStore metadata,
    StorageLocations locations,
    FileAccess access,
    StorageMigrationCopy copy,
    ILogger<StorageMigration>? logger = null) : IStorageMigration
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

                var outcome = MigrationOutcome.Planned;
                if (blob.Length > request.MaximumBytes)
                    outcome = MigrationOutcome.TooLarge;
                else if (!request.DryRun)
                    outcome = await copy.RunAsync(before, slot, blob, source, destination, request, cancellationToken);

                OperationMetrics.Migration.Add(1, new KeyValuePair<string, object?>("outcome", outcome.ToString()));
                logger?.LogInformation("Storage migration evaluated file {FileId}, slot {Slot}, outcome {Outcome}",
                    file.Id, slot, outcome);
                results.Add(new ObjectMigrationResult(file.Id, slot, blob.Id, outcome));
            }
        }

        return new StorageMigrationPage(page.Count == request.Limit ? page[^1].Id : null, results);
    }
}