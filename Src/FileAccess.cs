using FileManager.Domain.Exceptions;
using FileManager.Persistence;

namespace FileManager;

/// <summary>Actor information supplied by the host after authentication.</summary>
public sealed record FileActor(string Subject, string OwnerScope);

public enum FilePermission { Upload, Edit, CompleteUpload, NotifyUpload, Read, Attach, Delete, Transfer, Maintain }

public sealed record FileAuthorizationRequest(
    FileActor Actor, FilePermission Permission, string OwnerScope, Guid? FileId = null, string? Purpose = null, string? DestinationScope = null);

/// <summary>SDK authorization hook. Decisions about host identities and privileged operations belong here.</summary>
public interface IFileAccessPolicy
{
    Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default);
}

internal sealed class FileAccess(IFileAccessPolicy policy)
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
        if (!IsInScope(actor, ownerScope))
            return false;

        return await policy.IsAllowedAsync(new(actor, permission, ownerScope, fileId, purpose), ct);
    }

    internal async Task<FileSnapshot> FindForTransferAsync(IMetadataStore metadata, FileActor actor,
        Guid fileId, string destination, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(destination) || destination.Any(char.IsControl))
            throw new FileOperationException(FileError.InvalidRequest);

        var file = await metadata.FindAsync(fileId, ct);
        if (file is null || file.Upload.IsContentAnchor || !IsInScope(actor, file.Upload.OwnerScope))
            throw new FileOperationException(FileError.NotFound);

        if (!await policy.IsAllowedAsync(new(actor, FilePermission.Transfer, file.Upload.OwnerScope,
                file.Id, file.Upload.Purpose, destination), ct))
            throw new FileOperationException(FileError.Forbidden);

        return file;
    }

    internal async Task<FileSnapshot> FindAuthorizedAsync(IMetadataStore metadata, FileActor actor,
        Guid fileId, FilePermission permission, CancellationToken ct)
    {
        var file = await metadata.FindAsync(fileId, ct);
        if (file is null || file.Upload.IsContentAnchor ||
            !await AllowsAsync(actor, permission, file.Upload.OwnerScope, file.Id, file.Upload.Purpose, ct))
            throw new FileOperationException(FileError.NotFound);

        return file;
    }

    private static bool IsInScope(FileActor actor, string ownerScope) =>
        !string.IsNullOrWhiteSpace(actor.Subject) && !string.IsNullOrWhiteSpace(actor.OwnerScope) &&
        !actor.OwnerScope.Any(char.IsControl) && string.Equals(actor.OwnerScope, ownerScope, StringComparison.Ordinal);
}

internal sealed class DenyFileAccess : IFileAccessPolicy
{
    public Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}