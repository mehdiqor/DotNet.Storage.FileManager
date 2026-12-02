using FileManager.Application.Contracts.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal sealed class FileCleanup(
    IMetadataStore metadata,
    ContentPins pins,
    FileDeletionCleanup deletion,
    RepresentationRetirement retirement,
    FileLifecycleOptions options,
    TimeProvider clock)
{
    internal async Task<FileCleanupResult> ProcessAsync(string scope, Guid? after, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var files = await metadata.ListScopeAsync(scope, after, limit, ct);
        var anchorScope = BlobPublisher.AnchorScope(scope);
        var anchors = await metadata.ListScopeAsync(anchorScope, after, limit, ct);
        var page = files.Concat(anchors).OrderBy(file => file.Id).Take(limit).ToArray();
        var deleted = 0;
        foreach (var candidate in page)
        {
            if (candidate.Upload.OwnerScope != (candidate.Upload.IsContentAnchor ? anchorScope : scope))
                continue;

            var file = candidate;
            if (file.Upload.IsContentAnchor && file.State == FileLifecycle.Available)
                file = await pins.ReconcileAsync(file, ct);

            var now = clock.GetUtcNow();
            if ((file.Upload.IsContentAnchor && file.State == FileLifecycle.Available && file.References.IsEmpty) ||
                (!file.Upload.IsContentAnchor && file.State == FileLifecycle.Pending && file.Upload.ExpiresAt <= now))
            {
                await FileMaintenance.RequestAsync(metadata, file, options.CleanupGracePeriod, clock, ct);
                continue;
            }

            if (file.State == FileLifecycle.Available)
                await retirement.RunAsync(file, ct);
            if (file.State == FileLifecycle.Deleting && await deletion.RunAsync(file, ct))
                deleted++;
        }

        return new FileCleanupResult(deleted, page.Length == limit ? page[^1].Id : null);
    }
}