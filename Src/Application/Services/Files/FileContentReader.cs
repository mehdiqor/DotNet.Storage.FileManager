using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Files;

internal sealed class FileContentReader(
    FileVisibility visibility,
    FileLifecycleOptions options,
    TimeProvider clock,
    ScanState scans,
    StorageLocations locations,
    ILogger<FileContentReader>? logger = null)
{
    private readonly ILogger<FileContentReader> _logger = logger ?? NullLogger<FileContentReader>.Instance;

    internal async Task<FileDownload> OpenAsync(FileActor actor, Guid fileId, RepresentationSlot slot = RepresentationSlot.Main,
        string? range = null, string? ifRange = null, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Opening file {FileId} representation {Slot}", fileId, slot);
        var (file, blob, stored, _, source) = await FindAvailableAsync(actor, fileId, slot, cancellationToken);
        var part = FileRanges.Parse(range, ifRange, blob.Length);
        var read = await source.OpenAsync(blob.Key, part, stored, cancellationToken);
        return file.ToDownload(blob, read, part, slot);
    }

    internal async Task<Uri> GetLinkAsync(FileActor actor, Guid fileId, TimeSpan lifetime,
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
        var file = await visibility.FindAsync(actor, id, ct) ?? throw new FileOperationException(FileError.NotFound);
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
}