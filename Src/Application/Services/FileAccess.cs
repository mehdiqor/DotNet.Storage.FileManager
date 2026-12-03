using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using FilePorter.Infrastructure.Repositories;

namespace FilePorter.Application.Services;

internal sealed class FileAccess(IFileAccessPolicy policy, GuardedMetadataStore metadata)
{
    internal async Task DemandScopeAsync(
        FileActor actor,
        FilePermission permission,
        CancellationToken ct,
        string? purpose = null)
    {
        var request = new FileAuthorizationRequest(actor, permission, actor.OwnerScope, Purpose: purpose);
        if (!await IsAllowedAsync(request, ct))
            throw new FileOperationException(FileError.Forbidden);
    }

    internal async Task<bool> AllowsAsync(
        FileActor actor,
        CatalogFile file,
        FilePermission permission,
        CancellationToken ct)
    {
        var request = new FileAuthorizationRequest(actor, permission, file.OwnerScope, file.Id, file.Purpose);
        return await IsAllowedAsync(request, ct);
    }

    internal async Task<CatalogFile> FindAsync(
        FileActor actor,
        Guid id,
        FilePermission permission,
        CancellationToken ct)
    {
        var file = await metadata.FindFileAsync(id, ct);
        if (file is null || !await AllowsAsync(actor, file, permission, ct))
            throw new FileOperationException(FileError.NotFound);

        return file;
    }

    internal async Task<CatalogFile> FindAvailableAsync(
        FileActor actor,
        Guid id,
        FilePermission permission,
        CancellationToken ct)
    {
        var file = await FindAsync(actor, id, permission, ct);
        if (file.State == FileLifecycle.Available)
            return file;

        var error = permission == FilePermission.Edit ? FileError.Unavailable : FileError.NotFound;
        throw new FileOperationException(error);
    }

    private async Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken ct)
    {
        var actor = request.Actor;
        if (string.IsNullOrWhiteSpace(actor.Subject) ||
            string.IsNullOrWhiteSpace(actor.OwnerScope) ||
            actor.OwnerScope.Any(char.IsControl) ||
            actor.OwnerScope != request.OwnerScope)
            return false;

        return await policy.IsAllowedAsync(request, ct);
    }
}