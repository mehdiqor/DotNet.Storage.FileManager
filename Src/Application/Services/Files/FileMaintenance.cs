using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces.Files;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileMaintenance(IMetadataStore metadata, FileAccess access, FileCleanup cleanup,
    FileLifecycleOptions options, TimeProvider clock, ILogger<FileMaintenance>? logger = null) : IFileMaintenance
{
    private readonly ILogger<FileMaintenance> _logger = logger ?? NullLogger<FileMaintenance>.Instance;

    public async Task<FileDeletionResult> DeleteAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default)
    {
        var file = await metadata.FindAsync(fileId, cancellationToken);
        if (file is null || file.Upload.IsContentAnchor ||
            !await access.AllowsAsync(actor, FilePermission.Delete, file.Upload.OwnerScope, file.Id,
                file.Upload.Purpose, cancellationToken))
            return new FileDeletionResult(fileId, DeletionOutcome.Missing);

        _logger.LogInformation("Requesting deletion of file {FileId}", file.Id);
        var scheduled = await RequestAsync(metadata, file, options.CleanupGracePeriod, clock, cancellationToken);
        _logger.LogInformation("Requested deletion of file {FileId} with outcome {Outcome}", file.Id, scheduled.Outcome);
        return scheduled;
    }

    public async Task<IReadOnlyList<FileDeletionResult>> DeleteManyAsync(FileActor actor, IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default)
    {
        if (fileIds.Count > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var results = new List<FileDeletionResult>(fileIds.Count);
        foreach (var id in fileIds.Distinct())
            results.Add(await DeleteAsync(actor, id, cancellationToken));

        return results;
    }

    public async Task<IReadOnlyList<FileDeletionResult>> DeleteByEntityAsync(IMetadataStore transaction, FileActor actor,
        FileEntity entity, CancellationToken cancellationToken = default)
    {
        FileReferences.RequireEnlisted(transaction);
        await access.DemandAsync(actor, FilePermission.Delete, actor.OwnerScope, null, null, cancellationToken);
        var files = new List<FileSnapshot>();
        await foreach (var file in FileCatalog.InScopeAsync(transaction, actor.OwnerScope, null, cancellationToken,
            new MetadataLookup(Reference: new HostReference(entity.Kind, entity.RecordId, string.Empty))))
        {
            if (!file.References.Any(reference => Matches(reference, entity)))
                continue;

            await access.DemandAsync(actor, FilePermission.Delete, file.Upload.OwnerScope, file.Id, file.Upload.Purpose,
                cancellationToken);
            files.Add(file);
        }

        var results = new List<FileDeletionResult>(files.Count);
        foreach (var file in files)
        {
            var revision = file.Revision;
            foreach (var reference in file.References.Where(reference => Matches(reference, entity)))
            {
                var response = await transaction.ApplyAsync(new RemoveReference(file.Id, Guid.NewGuid(), revision,
                    clock.GetUtcNow(), reference), cancellationToken);
                if (response.Outcome != MetadataOutcome.Applied || response.Revision is not { } next)
                    throw new FileOperationException(FileError.Conflict);
                revision = next;
            }

            var latest = await transaction.FindAsync(file.Id, cancellationToken)
                ?? throw new FileOperationException(FileError.Conflict);
            var outcome = await RequestAsync(transaction, latest, options.CleanupGracePeriod, clock, cancellationToken);
            if (outcome.Outcome == DeletionOutcome.Contended)
                throw new FileOperationException(FileError.Conflict);
            results.Add(outcome);
        }

        return results;
    }

    public async Task<FileMaintenancePage> RemoveScopeAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var page = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var results = new List<FileDeletionResult>();
        foreach (var file in page)
        {
            if (!file.Upload.IsContentAnchor && file.Upload.OwnerScope == actor.OwnerScope &&
                await access.AllowsAsync(actor, FilePermission.Delete, file.Upload.OwnerScope, file.Id,
                    file.Upload.Purpose, cancellationToken))
                results.Add(await RequestAsync(metadata, file, options.CleanupGracePeriod, clock, cancellationToken));
        }

        return new FileMaintenancePage(results, page.Count == limit ? page[^1].Id : null);
    }

    public async Task TransferAsync(FileActor actor, Guid fileId, string destinationScope,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindForTransferAsync(metadata, actor, fileId, destinationScope, cancellationToken);
        if (file.Upload.OwnerScope == destinationScope)
            return;
        if (!file.References.IsEmpty)
            throw new FileOperationException(FileError.AttachmentProtected);

        _logger.LogInformation("Transferring ownership of file {FileId}", file.Id);
        var result = await metadata.ApplyAsync(new TransferOwnership(file.Id, Guid.NewGuid(), file.Revision,
            clock.GetUtcNow(), destinationScope), cancellationToken);
        if (result.Outcome != MetadataOutcome.Applied)
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Transferred ownership of file {FileId}", file.Id);
    }

    public async Task<FileTransferPage> TransferScopeAsync(FileActor actor, string destinationScope, Guid? after = null,
        int limit = 100, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000 || string.IsNullOrWhiteSpace(destinationScope) || destinationScope.Any(char.IsControl))
            throw new FileOperationException(FileError.InvalidRequest);
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var page = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var results = new List<FileTransferResult>();

        foreach (var file in page.Where(file => !file.Upload.IsContentAnchor &&
                    file.Upload.OwnerScope == actor.OwnerScope && file.State == FileLifecycle.Available))
        {
            try
            {
                await TransferAsync(actor, file.Id, destinationScope, cancellationToken);
                results.Add(new FileTransferResult(file.Id, TransferOutcome.Transferred));
            }
            catch (FileOperationException exception) when (exception.Code is FileError.Forbidden or FileError.NotFound)
            {
                // A scope-wide request cannot reveal inaccessible files.
            }
            catch (FileOperationException exception) when (exception.Code is FileError.AttachmentProtected or FileError.Conflict)
            {
                results.Add(new FileTransferResult(file.Id, exception.Code == FileError.AttachmentProtected
                    ? TransferOutcome.RetainedByReference
                    : TransferOutcome.Contended));
            }
        }

        return new FileTransferPage(results, page.Count == limit ? page[^1].Id : null);
    }

    public async Task<FileCleanupResult> CleanupAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        return await cleanup.ProcessAsync(actor.OwnerScope, after, limit, cancellationToken);
    }

    internal static async Task<FileDeletionResult> RequestAsync(IMetadataStore store, FileSnapshot file, TimeSpan grace,
        TimeProvider clock, CancellationToken ct)
    {
        if (file.State is FileLifecycle.Deleted or FileLifecycle.Deleting)
            return new FileDeletionResult(file.Id, DeletionOutcome.Scheduled);
        if (!file.References.IsEmpty)
            return new FileDeletionResult(file.Id, DeletionOutcome.RetainedByReference);

        var now = clock.GetUtcNow();
        var result = await store.ApplyAsync(new RequestDeletion(file.Id, Guid.NewGuid(), file.Revision, now,
            Guid.NewGuid(), now.Add(grace)), ct);
        return new FileDeletionResult(file.Id, result.Outcome == MetadataOutcome.Applied
            ? DeletionOutcome.Scheduled
            : DeletionOutcome.Contended);
    }

    internal static bool Matches(HostReference reference, FileEntity entity) =>
        reference.Kind == entity.Kind && reference.RecordId == entity.RecordId;
}