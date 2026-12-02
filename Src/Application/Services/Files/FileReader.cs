using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileReader(IMetadataStore metadata, FileAccess access,
    FileLifecycleOptions options, TimeProvider clock, ScanState scans, StorageLocations locations, ILogger<FileReader>? logger = null, IFileLinkResolver? links = null) : IFileReader
{
    private readonly ILogger<FileReader> _logger = logger ?? NullLogger<FileReader>.Instance;

    public async Task<FileRes> GetAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Reading metadata for file {FileId}", fileId);
        var file = await FindVisibleAsync(actor, fileId, cancellationToken);
        return await MapAsync(file ?? throw new FileOperationException(FileError.NotFound), cancellationToken);
    }

    public async Task<bool> ExistsAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default) =>
        await FindVisibleAsync(actor, fileId, cancellationToken) is not null;

    public async Task<IReadOnlyList<FileRes>> GetManyAsync(FileActor actor, IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default)
    {
        if (fileIds.Count > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var snapshots = (await metadata.FindManyAsync(fileIds, cancellationToken)).ToDictionary(file => file.Id);
        var results = new List<FileRes>(fileIds.Count);
        foreach (var id in fileIds.Distinct())
        {
            if (snapshots.TryGetValue(id, out var file) && await CanReadAsync(actor, file, cancellationToken))
                results.Add(await MapAsync(file, cancellationToken));
        }

        return results;
    }

    public async Task<FilePage> ListAsync(FileActor actor, FileQuery query, CancellationToken cancellationToken = default)
    {
        if (query.Limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        await access.DemandAsync(actor, FilePermission.Read, actor.OwnerScope, null, null, cancellationToken);
        var filter = query.LinkedTo is { } linked ? new MetadataLookup(Reference: linked)
            : query.Entity is { } entityFilter ? new(Reference: new(entityFilter.Kind, entityFilter.RecordId, string.Empty))
            : query.Status is { } statusFilter ? new(Status: statusFilter)
            : null;
        var results = new List<FileRes>(query.Limit);
        await foreach (var file in FileCatalog.InScopeAsync(metadata, actor.OwnerScope, query.After, cancellationToken, filter))
        {
            if ((query.Status is { } status && status != file.State) ||
                (query.LinkedTo is { } reference && !file.References.Contains(reference)) ||
                (query.Entity is { } entity && !file.References.Any(reference => FileMaintenance.Matches(reference, entity))) ||
                !await CanReadAsync(actor, file, cancellationToken))
                continue;

            results.Add(await MapAsync(file, cancellationToken));
            if (results.Count == query.Limit)
                return new(results, file.Id);
        }

        return new(results, null);
    }

    public async Task<FileRes?> FindByKeyAsync(FileActor actor, string key, CancellationToken cancellationToken = default) =>
        await FindByBlobAsync(actor, new(StorageKey: key), blob => blob.Key == key && locations.Find(blob.Store) is not null, cancellationToken);

    public async Task<FileRes?> FindBySha256Async(FileActor actor, string digest, CancellationToken cancellationToken = default) =>
        await FindByBlobAsync(actor, new(Digest: digest), blob => string.Equals(blob.Sha256, digest, StringComparison.OrdinalIgnoreCase),
            cancellationToken);

    public async Task<FileDownload> OpenAsync(FileActor actor, Guid fileId, RepresentationSlot slot = RepresentationSlot.Main,
        string? range = null, string? ifRange = null, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Opening file {FileId} representation {Slot}", fileId, slot);
        var (file, blob, stored, _, source) = await FindAvailableAsync(actor, fileId, slot, cancellationToken);
        var part = FileRanges.Parse(range, ifRange, blob.Length);
        var read = await source.OpenAsync(blob.Key, part, stored, cancellationToken);
        return file.ToDownload(blob, read, part, slot);
    }

    public async Task<Uri> GetLinkAsync(FileActor actor, Guid fileId, TimeSpan lifetime,
        RepresentationSlot slot = RepresentationSlot.Main, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Checking availability for a link to file {FileId}", fileId);
        var issuedAt = clock.GetUtcNow();
        var (file, blob, _, scan, source) = await FindAvailableAsync(actor, fileId, slot, cancellationToken);
        if (scan?.Verdict == ScanVerdict.Unscanned)
            throw new FileOperationException(FileError.Unavailable);
        if (!source.SupportsPrivateLinks)
            throw new FileOperationException(FileError.PrivateLinksUnsupported);
        if (lifetime <= TimeSpan.Zero || lifetime > options.MaximumDownloadLinkLifetime)
            throw new FileOperationException(FileError.InvalidRequest);

        return await source.SignDownloadAsync(blob.Key, issuedAt.Add(lifetime), blob.ContentType,
            blob.DownloadName(file.Upload.Name, slot), cancellationToken, blob.VersionId);
    }

    private async Task<(FileSnapshot File, BlobVersion Blob, StoredObject Stored, BlobScan? Scan, IObjectStorage Source)> FindAvailableAsync(
        FileActor actor, Guid id, RepresentationSlot slot, CancellationToken ct)
    {
        var file = await FindVisibleAsync(actor, id, ct) ?? throw new FileOperationException(FileError.NotFound);
        var blob = file.GetRepresentation(slot);

        if (file.State != FileLifecycle.Available || blob is null || locations.Find(blob.Store) is not { } source)
            throw new FileOperationException(FileError.Unavailable);

        var scan = await scans.ResolveAsync(blob, ct);
        if (!FileSnapshotExtensions.CanExpose(scan))
            throw new FileOperationException(FileError.Unavailable);

        var stored = await source.StatAsync(blob.Key, ct, blob.VersionId);
        if (stored is null || stored.Length != blob.Length ||
            (blob.ETag is { } etag && !string.Equals(etag, stored.ETag, StringComparison.Ordinal)))
            throw new FileOperationException(FileError.Unavailable);

        return (file, blob, stored, scan, source);
    }

    private async Task<FileRes> MapAsync(FileSnapshot file, CancellationToken ct)
    {
        var main = file.GetRepresentation(RepresentationSlot.Main);
        var thumbnail = file.GetRepresentation(RepresentationSlot.Thumbnail);
        var scan = main is null ? null : await scans.ResolveAsync(main, ct);
        var thumbnailScan = thumbnail is null ? null : await scans.ResolveAsync(thumbnail, ct);
        return file.ToResponse(scan, thumbnailScan, links);
    }

    private async Task<FileSnapshot?> FindVisibleAsync(FileActor actor, Guid id, CancellationToken ct)
    {
        var file = await metadata.FindAsync(id, ct);
        return file is not null && await CanReadAsync(actor, file, ct) ? file : null;
    }

    private async Task<FileRes?> FindByBlobAsync(FileActor actor, MetadataLookup filter, Func<BlobVersion, bool> matches, CancellationToken ct)
    {
        await access.DemandAsync(actor, FilePermission.Read, actor.OwnerScope, null, null, ct);
        await foreach (var file in FileCatalog.InScopeAsync(metadata, actor.OwnerScope, null, ct, filter))
        {
            if (file.State == FileLifecycle.Available &&
                file.Versions.Any(blob => (blob.Id == file.ActiveBlobId || blob.Id == file.ThumbnailBlobId) && matches(blob)) &&
                await CanReadAsync(actor, file, ct))
                return await MapAsync(file, ct);
        }

        return null;
    }

    private async Task<bool> CanReadAsync(FileActor actor, FileSnapshot file, CancellationToken ct) =>
        !file.Upload.IsContentAnchor && file.State is FileLifecycle.Available or FileLifecycle.Pending &&
        await access.AllowsAsync(actor, FilePermission.Read, file.Upload.OwnerScope, file.Id, file.Upload.Purpose, ct);
}