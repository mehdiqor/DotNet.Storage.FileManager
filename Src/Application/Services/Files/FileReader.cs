using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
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

internal sealed class FileReader(
    IMetadataStore metadata,
    FileAccess access,
    FileVisibility visibility,
    FileContentReader content,
    ScanState scans,
    StorageLocations locations,
    ILogger<FileReader>? logger = null,
    IFileLinkResolver? links = null) : IFileReader
{
    private readonly ILogger<FileReader> _logger = logger ?? NullLogger<FileReader>.Instance;

    public async Task<FileRes> GetAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Reading metadata for file {FileId}", fileId);
        var file = await visibility.FindAsync(actor, fileId, cancellationToken);
        return await MapAsync(file ?? throw new FileOperationException(FileError.NotFound), cancellationToken);
    }

    public async Task<bool> ExistsAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default) =>
        await visibility.FindAsync(actor, fileId, cancellationToken) is not null;

    public async Task<IReadOnlyList<FileRes>> GetManyAsync(FileActor actor, IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default)
    {
        if (fileIds.Count > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        var snapshots = (await metadata.FindManyAsync(fileIds, cancellationToken)).ToDictionary(file => file.Id);
        var results = new List<FileRes>(fileIds.Count);
        foreach (var id in fileIds.Distinct())
        {
            if (snapshots.TryGetValue(id, out var file) && await visibility.CanReadAsync(actor, file, cancellationToken))
                results.Add(await MapAsync(file, cancellationToken));
        }

        return results;
    }

    public async Task<FilePage> ListAsync(FileActor actor, FileQuery query, CancellationToken cancellationToken = default)
    {
        if (query.Limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);

        await access.DemandAsync(actor, FilePermission.Read, actor.OwnerScope, null, null, cancellationToken);
        MetadataLookup? filter = null;
        if (query.LinkedTo is { } linked)
            filter = new MetadataLookup(Reference: linked);
        else if (query.Entity is { } entityFilter)
            filter = new MetadataLookup(Reference: new HostReference(entityFilter.Kind, entityFilter.RecordId, string.Empty));
        else if (query.Status is { } statusFilter)
            filter = new MetadataLookup(Status: statusFilter);

        var results = new List<FileRes>(query.Limit);
        await foreach (var file in FileCatalog.InScopeAsync(metadata, actor.OwnerScope, query.After, cancellationToken, filter))
        {
            if ((query.Status is { } status && status != file.State) ||
                (query.LinkedTo is { } reference && !file.References.Contains(reference)) ||
                (query.Entity is { } entity && !file.References.Any(reference => FileMaintenance.Matches(reference, entity))) ||
                !await visibility.CanReadAsync(actor, file, cancellationToken))
                continue;

            results.Add(await MapAsync(file, cancellationToken));
            if (results.Count == query.Limit)
                return new FilePage(results, file.Id);
        }

        return new FilePage(results, null);
    }

    public async Task<FileRes?> FindByKeyAsync(FileActor actor, string key, CancellationToken cancellationToken = default) =>
        await FindByBlobAsync(actor, new MetadataLookup(StorageKey: key), blob => blob.Key == key && locations.Find(blob.Store) is not null, cancellationToken);

    public async Task<FileRes?> FindBySha256Async(FileActor actor, string digest, CancellationToken cancellationToken = default) =>
        await FindByBlobAsync(actor, new MetadataLookup(Digest: digest), blob => string.Equals(blob.Sha256, digest, StringComparison.OrdinalIgnoreCase),
            cancellationToken);

    public async Task<FileDownload> OpenAsync(FileActor actor, Guid fileId, RepresentationSlot slot = RepresentationSlot.Main,
        string? range = null, string? ifRange = null, CancellationToken cancellationToken = default) =>
        await content.OpenAsync(actor, fileId, slot, range, ifRange, cancellationToken);

    public async Task<Uri> GetLinkAsync(FileActor actor, Guid fileId, TimeSpan lifetime,
        RepresentationSlot slot = RepresentationSlot.Main, CancellationToken cancellationToken = default) =>
        await content.GetLinkAsync(actor, fileId, lifetime, slot, cancellationToken);

    private async Task<FileRes> MapAsync(FileSnapshot file, CancellationToken ct)
    {
        var main = file.GetRepresentation(RepresentationSlot.Main);
        var thumbnail = file.GetRepresentation(RepresentationSlot.Thumbnail);
        var scan = main is null ? null : await scans.ResolveAsync(main, ct);
        var thumbnailScan = thumbnail is null ? null : await scans.ResolveAsync(thumbnail, ct);
        return file.ToResponse(scan, thumbnailScan, links);
    }

    private async Task<FileRes?> FindByBlobAsync(FileActor actor, MetadataLookup filter, Func<BlobVersion, bool> matches, CancellationToken ct)
    {
        await access.DemandAsync(actor, FilePermission.Read, actor.OwnerScope, null, null, ct);
        await foreach (var file in FileCatalog.InScopeAsync(metadata, actor.OwnerScope, null, ct, filter))
        {
            if (file.State == FileLifecycle.Available &&
                file.Versions.Any(blob => (blob.Id == file.ActiveBlobId || blob.Id == file.ThumbnailBlobId) && matches(blob)) &&
                await visibility.CanReadAsync(actor, file, ct))
                return await MapAsync(file, ct);
        }

        return null;
    }
}