using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Operations;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Uploads;

internal sealed class UploadStaging(StorageLocations locations, TimeProvider clock)
{
    internal async Task<UploadSessionRes> DescribeAsync(FileSnapshot file, UploadBatch batch, CancellationToken ct)
    {
        var links = new Dictionary<Guid, Uri>();
        if (!batch.Canceled && batch.ExpiresAt > clock.GetUtcNow() && file.State is FileLifecycle.Pending or FileLifecycle.Available)
        {
            foreach (var target in batch.Targets.Where(target => target.PublishedBlobId is null))
            {
                links[target.Id] = await Resolve(batch).SignAsync(Key(file.Id, batch.Id, target.Id),
                    ObjectLinkAccess.Write, batch.ExpiresAt, target.MediaType, ct);
            }
        }

        return batch.ToResponse(file.Id, links);
    }

    internal void DemandActive(FileSnapshot file, UploadBatch batch)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            throw new FileOperationException(FileError.Unavailable);
        if (batch.Canceled || batch.ExpiresAt <= clock.GetUtcNow())
            throw new FileOperationException(FileError.Expired);
    }

    internal void RequirePrivateLinks()
    {
        if (!locations.For(StorageArea.Temporary).SupportsPrivateLinks)
            throw new FileOperationException(FileError.PrivateLinksUnsupported);
    }

    internal IObjectStorage Resolve(UploadBatch batch) => batch.StagingStore is { } identity
        ? locations.Find(identity) ?? throw new FileOperationException(FileError.Unavailable)
        : locations.Default;

    internal static (UploadBatch Batch, UploadTargetState Target) FindTarget(FileSnapshot file, Guid session, Guid target)
    {
        var batch = file.Uploads.FirstOrDefault(value => value.Id == session);
        var selected = batch?.Targets.FirstOrDefault(value => value.Id == target);
        if (batch is null || selected is null)
            throw new FileOperationException(FileError.NotFound);

        return (batch, selected);
    }

    internal static string Key(Guid file, Guid session, Guid target) => $"staging/{file:N}/{session:N}/{target:N}";

    internal static bool SameVersion(string? first, string? second) =>
        first is not null && second is not null && first.Trim('"') == second.Trim('"');
}