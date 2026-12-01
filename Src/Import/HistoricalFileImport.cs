using FileManager.Application.DTOs;
using FileManager.Domain.Exceptions;
using FileManager.Files;
using FileManager.Operations;
using FileManager.Persistence;
using FileManager.Uploads;

namespace FileManager.Import;

public sealed record HistoricalRepresentation(Guid Id, string Store, string Key, string Sha256, long Length,
    string MediaType, BlobScan? Scan = null, string? VersionId = null, bool Shared = false);

public sealed record HistoricalFile(Guid Id, string OwnerScope, string Purpose, string Name, DateTimeOffset CreatedAt,
    HistoricalRepresentation Main, HistoricalRepresentation? Thumbnail = null,
    IReadOnlyList<HostReference>? References = null, string? Title = null);

/// <summary>Verified references to immutable historical objects. Keep the source frozen through the host commit.</summary>
public sealed class PreparedHistoricalFile
{
    internal PreparedHistoricalFile(HistoricalFile file, BlobVersion main, BlobVersion? thumbnail, string fingerprint)
    {
        File = file;
        Main = main;
        Thumbnail = thumbnail;
        Fingerprint = fingerprint;
    }

    internal HistoricalFile File { get; }
    internal BlobVersion Main { get; }
    internal BlobVersion? Thumbnail { get; }
    internal string Fingerprint { get; }
}

public interface IHistoricalFileImport
{
    Task<PreparedHistoricalFile> VerifyAsync(FileActor actor, HistoricalFile record, long maximumBytes,
        CancellationToken cancellationToken = default);
    Task<MetadataOutcome> StageAsync(IMetadataStore transaction, FileActor actor, PreparedHistoricalFile prepared,
        CancellationToken cancellationToken = default);
}

internal sealed class HistoricalFileImport(StorageLocations locations, VerifiedObjectTransfer transfer,
    UploadValidation validation, FileAccess access, TimeProvider clock) : IHistoricalFileImport
{
    public async Task<PreparedHistoricalFile> VerifyAsync(FileActor actor, HistoricalFile record, long maximumBytes,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, record.OwnerScope, record.Id, record.Purpose, cancellationToken);
        validation.ValidateName(record.Name, record.Title);
        if (maximumBytes <= 0 || record.Id == Guid.Empty || record.CreatedAt.Offset != TimeSpan.Zero ||
            record.CreatedAt > clock.GetUtcNow() || record.Thumbnail?.Id == record.Main.Id ||
            (record.References ?? []).Any(reference => string.IsNullOrWhiteSpace(reference.Kind) ||
                string.IsNullOrWhiteSpace(reference.RecordId) || string.IsNullOrWhiteSpace(reference.Slot) ||
                reference.Kind == BlobPublisher.ContentReferenceKind))
            throw new FileOperationException(FileError.InvalidRequest);

        var snapshot = record with
        {
            References = (record.References ?? []).Distinct()
                .OrderBy(item => item.Kind, StringComparer.Ordinal).ThenBy(item => item.RecordId, StringComparer.Ordinal)
                .ThenBy(item => item.Slot, StringComparer.Ordinal).ToArray()
        };
        var main = await VerifyRepresentationAsync(snapshot.Main, snapshot.CreatedAt, maximumBytes, cancellationToken);
        var thumbnail = snapshot.Thumbnail is { } preview
            ? await VerifyRepresentationAsync(preview, snapshot.CreatedAt, maximumBytes, cancellationToken)
            : null;
        return new(snapshot, main, thumbnail, $"historical:{IntentHash.Compute(snapshot)}");
    }

    public async Task<MetadataOutcome> StageAsync(IMetadataStore transaction, FileActor actor, PreparedHistoricalFile prepared,
        CancellationToken cancellationToken = default)
    {
        FileReferences.RequireEnlisted(transaction);
        var file = prepared.File;
        await access.DemandAsync(actor, FilePermission.Maintain, file.OwnerScope, file.Id, file.Purpose, cancellationToken);
        if (await transaction.FindAsync(file.Id, cancellationToken) is { } found)
        {
            if (found.Upload.OwnerScope != file.OwnerScope || found.Upload.IdempotencyKey != prepared.Fingerprint ||
                found.State != FileLifecycle.Available)
                throw new FileOperationException(FileError.Conflict);

            return MetadataOutcome.Replayed;
        }

        var now = clock.GetUtcNow();
        var main = await EnsureOwnershipAsync(transaction, file, prepared.Main, file.Main.Shared, now, cancellationToken);
        var targets = new List<UploadTargetState> { ToTarget(main, RepresentationSlot.Main) };
        BlobVersion? thumbnail = null;
        if (prepared.Thumbnail is { } image && file.Thumbnail is { } historical)
        {
            thumbnail = await EnsureOwnershipAsync(transaction, file, image, historical.Shared, now, cancellationToken);
            targets.Add(ToTarget(thumbnail, RepresentationSlot.Thumbnail));
        }

        var expires = now.AddDays(1);
        var batch = new UploadBatch(Guid.NewGuid(), prepared.Fingerprint, expires, false, [.. targets]);
        var session = new UploadSession(file.OwnerScope, prepared.Fingerprint, file.Purpose, file.Name, expires, file.Title);
        var revision = await ApplyAsync(transaction, new ClaimUpload(file.Id, Guid.NewGuid(), file.CreatedAt, session)
        {
            Batch = batch
        }, cancellationToken);

        revision = await ApplyAsync(transaction, new PublishUploadTarget(file.Id, Guid.NewGuid(), revision, now,
            batch.Id, main.Id, main, main.VersionId ?? main.ETag), cancellationToken);
        if (thumbnail is not null)
        {
            revision = await ApplyAsync(transaction, new PublishUploadTarget(file.Id, Guid.NewGuid(), revision, now,
                batch.Id, thumbnail.Id, thumbnail, thumbnail.VersionId ?? thumbnail.ETag), cancellationToken);
        }

        foreach (var reference in file.References ?? [])
            revision = await ApplyAsync(transaction, new AddReference(file.Id, Guid.NewGuid(), revision, now, reference), cancellationToken);

        return MetadataOutcome.Applied;
    }

    private async Task<BlobVersion> VerifyRepresentationAsync(HistoricalRepresentation item, DateTimeOffset created,
        long maximum, CancellationToken ct)
    {
        if (item.Id == Guid.Empty || item.Length <= 0 || item.Sha256.Length != 64 || !item.Sha256.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(item.MediaType) || item.Scan is { } scan &&
            (string.IsNullOrWhiteSpace(scan.Policy) || scan.CheckedAt.Offset != TimeSpan.Zero ||
             scan.CheckedAt > clock.GetUtcNow() || !Enum.IsDefined(scan.Verdict)))
            throw new FileOperationException(FileError.InvalidRequest);

        var storage = locations.Find(item.Store) ?? throw new FileOperationException(FileError.Unavailable);
        var stored = await storage.StatAsync(item.Key, ct, item.VersionId) ?? throw new FileOperationException(FileError.Unavailable);
        var verdict = item.Scan ?? new("historical/v1", ScanVerdict.Unscanned, ScanReason.PolicyUnavailable, created);
        var blob = new BlobVersion(item.Id, item.Store, item.Key, item.Sha256.ToUpperInvariant(), item.Length, item.MediaType,
            created, ETag: stored.ETag, VersionId: item.VersionId ?? stored.VersionId, Scan: verdict);
        await using var verified = await transfer.ReadAsync(storage, blob, maximum, ct);
        return blob;
    }

    private static async Task<BlobVersion> EnsureOwnershipAsync(IMetadataStore store, HistoricalFile file, BlobVersion blob,
        bool shared, DateTimeOffset now, CancellationToken ct)
    {
        if (!shared)
            return blob;

        var scope = BlobPublisher.AnchorScope(file.OwnerScope);
        var identity = IntentHash.Compute(new { scope, file.Purpose, blob.Store, blob.Key, blob.VersionId });
        var id = VerifiedObjectTransfer.StableId($"historical-anchor/{identity}");
        var anchor = await store.FindAsync(id, ct);
        long revision;
        if (anchor is null)
        {
            var owner = new UploadSession(scope, identity, file.Purpose, "imported-content", DateTimeOffset.MaxValue,
                IsContentAnchor: true);
            revision = await ApplyAsync(store, new ClaimUpload(id, Guid.NewGuid(), now, owner), ct);
            revision = await ApplyAsync(store, new AttachVerifiedBlob(id, Guid.NewGuid(), revision, now,
                blob with { Id = id }), ct);
        }
        else
        {
            if (!anchor.Upload.IsContentAnchor || anchor.State != FileLifecycle.Available ||
                anchor.Upload.OwnerScope != scope || anchor.ActiveBlobId != id ||
                anchor.Versions.SingleOrDefault(version => version.Id == id) is not { } current ||
                current.Store != blob.Store || current.Key != blob.Key || current.Sha256 != blob.Sha256 ||
                current.VersionId != blob.VersionId || current.Scan?.Policy != blob.Scan?.Policy ||
                current.Scan?.Verdict != blob.Scan?.Verdict || current.ContentType != blob.ContentType)
                throw new FileOperationException(FileError.Conflict);

            revision = anchor.Revision;
        }

        await ApplyAsync(store, new AddReference(id, Guid.NewGuid(), revision, now,
            BlobPublisher.ContentReference(file.Id, blob.Id)), ct);
        return blob with { ContentAnchorId = id };
    }

    private static UploadTargetState ToTarget(BlobVersion blob, RepresentationSlot slot) =>
        new(blob.Id, slot, blob.ContentType, blob.Length, blob.Sha256);

    private static async Task<long> ApplyAsync(IMetadataStore store, MetadataCommand command, CancellationToken ct)
    {
        var result = await store.ApplyAsync(command, ct);
        return result.Outcome == MetadataOutcome.Applied && result.Revision is { } revision
            ? revision
            : throw new FileOperationException(FileError.Conflict);
    }
}