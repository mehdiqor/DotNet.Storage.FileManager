using FileManager.Application.Contracts;
using FileManager.Application.Interfaces;
using FileManager.Domain.Entities;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;

namespace FileManager.Application.Services;

internal sealed class FileAccess(IFileAccessPolicy policy, IMetadataStore metadata)
{
    internal async Task DemandAsync(FileActor actor, FilePermission permission, string ownerScope,
        Guid? fileId, string? purpose, CancellationToken ct)
    {
        if (!await AllowsAsync(actor, permission, ownerScope, fileId, purpose, ct))
            throw new FileOperationException(FileError.Forbidden);
    }

    internal async Task<bool> AllowsAsync(FileActor actor, FilePermission permission, string ownerScope,
        Guid? fileId, string? purpose, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(actor.Subject) || string.IsNullOrWhiteSpace(actor.OwnerScope) ||
            actor.OwnerScope.Any(char.IsControl) || actor.OwnerScope != ownerScope)
            return false;

        return await policy.IsAllowedAsync(new FileAuthorizationRequest(actor, permission, ownerScope, fileId, purpose), ct);
    }

    internal async Task<CatalogFile> FindAsync(FileActor actor, Guid id, FilePermission permission, CancellationToken ct)
    {
        var file = await metadata.FindFileAsync(id, ct);
        if (file is null || !await AllowsAsync(actor, permission, file.OwnerScope, id, file.Purpose, ct))
            throw new FileOperationException(FileError.NotFound);

        return file;
    }
}