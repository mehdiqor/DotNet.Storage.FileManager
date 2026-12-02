using FileManager.Application.Contracts;
using FileManager.Domain.Enums;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal sealed class FileVisibility(IMetadataStore metadata, FileAccess access)
{
    internal async Task<FileSnapshot?> FindAsync(FileActor actor, Guid id, CancellationToken ct)
    {
        var file = await metadata.FindAsync(id, ct);
        return file is not null && await CanReadAsync(actor, file, ct) ? file : null;
    }

    internal async Task<bool> CanReadAsync(FileActor actor, FileSnapshot file, CancellationToken ct) =>
        !file.Upload.IsContentAnchor && file.State is FileLifecycle.Available or FileLifecycle.Pending &&
        await access.AllowsAsync(actor, FilePermission.Read, file.Upload.OwnerScope, file.Id, file.Upload.Purpose, ct);
}