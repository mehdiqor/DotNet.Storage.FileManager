using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileReferences(FileAccess access, TimeProvider clock, FileLifecycleOptions lifecycle, ILogger<FileReferences>? logger = null)
    : IFileReferences
{
    private readonly ILogger<FileReferences> _logger = logger ?? NullLogger<FileReferences>.Instance;

    public async Task AttachAsync(IMetadataStore transaction, FileActor actor, Guid fileId, HostReference reference,
        CancellationToken cancellationToken = default)
    {
        Validate(transaction, reference);
        var file = await access.FindAuthorizedAsync(transaction, actor, fileId, FilePermission.Attach, cancellationToken);
        await transaction.FenceReferenceAsync(file.Upload.OwnerScope, reference, cancellationToken);
        file = await access.FindAuthorizedAsync(transaction, actor, fileId, FilePermission.Attach, cancellationToken);
        await ChangeAsync(transaction, file, reference, true, cancellationToken);
    }

    public async Task DetachAsync(IMetadataStore transaction, FileActor actor, Guid fileId, HostReference reference,
        CancellationToken cancellationToken = default)
    {
        Validate(transaction, reference);
        var file = await access.FindAuthorizedAsync(transaction, actor, fileId, FilePermission.Attach, cancellationToken);
        await transaction.FenceReferenceAsync(file.Upload.OwnerScope, reference, cancellationToken);
        file = await access.FindAuthorizedAsync(transaction, actor, fileId, FilePermission.Attach, cancellationToken);
        await ChangeAsync(transaction, file, reference, false, cancellationToken);
    }

    public async Task ReplaceAsync(IMetadataStore transaction, FileActor actor, HostReference reference,
        IReadOnlyCollection<Guid> fileIds, CancellationToken cancellationToken = default)
    {
        await ReplaceAsync(transaction, actor, reference, fileIds, scheduleDetachedDeletion: false, cancellationToken);
    }

    public async Task ReplaceAsync(IMetadataStore transaction, FileActor actor, HostReference reference,
        IReadOnlyCollection<Guid> fileIds, bool scheduleDetachedDeletion, CancellationToken cancellationToken = default)
    {
        Validate(transaction, reference);
        if (fileIds.Count > 1000)
            throw new FileOperationException(FileError.InvalidRequest);
        await access.DemandAsync(actor, FilePermission.Attach, actor.OwnerScope, null, null, cancellationToken);

        await transaction.FenceReferenceAsync(actor.OwnerScope, reference, cancellationToken);

        var requested = fileIds.ToHashSet();
        var changes = new List<(FileSnapshot File, bool Attach)>();
        foreach (var id in requested)
        {
            var file = await access.FindAuthorizedAsync(transaction, actor, id, FilePermission.Attach, cancellationToken);
            if (file.State != FileLifecycle.Available)
                throw new FileOperationException(FileError.Unavailable);
            if (!file.References.Contains(reference))
                changes.Add((file, true));
        }

        await foreach (var file in FileCatalog.InScopeAsync(transaction, actor.OwnerScope, null, cancellationToken,
            new MetadataLookup(Reference: reference)))
        {
            if (requested.Contains(file.Id) || !file.References.Contains(reference))
                continue;

            await access.DemandAsync(actor, FilePermission.Attach, file.Upload.OwnerScope, file.Id,
                file.Upload.Purpose, cancellationToken);
            if (scheduleDetachedDeletion)
                await access.DemandAsync(actor, FilePermission.Delete, file.Upload.OwnerScope, file.Id,
                    file.Upload.Purpose, cancellationToken);

            changes.Add((file, false));
        }

        foreach (var (file, attach) in changes.OrderBy(change => change.File.Id))
        {
            await ChangeAsync(transaction, file, reference, attach, cancellationToken);
            if (attach || !scheduleDetachedDeletion)
                continue;

            var detached = await transaction.FindAsync(file.Id, cancellationToken)
                ?? throw new FileOperationException(FileError.Conflict);
            var outcome = await FileMaintenance.RequestAsync(transaction, detached, lifecycle.CleanupGracePeriod,
                clock, cancellationToken);
            if (outcome.Outcome == DeletionOutcome.Contended)
                throw new FileOperationException(FileError.Conflict);
        }
    }

    internal static void RequireEnlisted(IMetadataStore transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (!transaction.IsEnlisted)
            throw new ArgumentException("Supply an SDK store enlisted in the host transaction.", nameof(transaction));
    }

    private async Task ChangeAsync(IMetadataStore transaction, FileSnapshot file, HostReference reference, bool attach,
        CancellationToken ct)
    {
        if (file.State != FileLifecycle.Available)
            throw new FileOperationException(FileError.Unavailable);
        if (file.References.Contains(reference) == attach)
            return;

        _logger.LogInformation("Staging reference change for file {FileId}. Attach {Attach}", file.Id, attach);
        var now = clock.GetUtcNow();
        MetadataCommand command = attach
            ? new AddReference(file.Id, Guid.NewGuid(), file.Revision, now, reference)
            : new RemoveReference(file.Id, Guid.NewGuid(), file.Revision, now, reference);

        var result = await transaction.ApplyAsync(command, ct);
        if (result.Outcome != MetadataOutcome.Applied)
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Staged reference change for file {FileId}. Attach {Attach}", file.Id, attach);
    }

    private static void Validate(IMetadataStore transaction, HostReference reference)
    {
        RequireEnlisted(transaction);
        if (string.IsNullOrWhiteSpace(reference.Kind) || string.IsNullOrWhiteSpace(reference.RecordId) ||
            string.IsNullOrWhiteSpace(reference.Slot) || reference.Kind == BlobPublisher.ContentReferenceKind)
            throw new FileOperationException(FileError.InvalidRequest);
    }
}