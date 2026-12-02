using System.Security.Cryptography;
using FileManager.Application.Contracts;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Uploads;

internal sealed class BlobPublisher(IMetadataStore metadata, StorageLocations locations, ScanCoordinator scanner, TimeProvider clock)
{
    private IObjectStorage Storage => locations.Primary;

    internal const string ContentReferenceKind = "filemanager:content";

    internal async Task<BlobVersion> PublishAsync(FileSnapshot file, UploadTargetState target,
        VerifiedUpload upload, bool reuse, CancellationToken ct)
    {
        if (!reuse)
        {
            var key = $"objects/{file.Id:N}/{target.Id:N}/{upload.Digest}";
            var persisted = await WriteVerifiedAsync(key, target.MediaType, upload, ct);
            OperationMetrics.Uploaded.Add(upload.Length);
            var verdict = await ScanAsync(upload, target.Name ?? file.Upload.Name, ct);
            return new BlobVersion(target.Id, Storage.Identity, key, upload.Digest, upload.Length,
                target.MediaType, clock.GetUtcNow(), ETag: persisted.ETag, VersionId: persisted.VersionId, Scan: verdict,
                Name: target.Name, Title: target.Title);
        }

        var scope = AnchorScope(file.Upload.OwnerScope);
        var identity = IntentHash.Compute(new
        {
            Storage.Identity,
            ScannerPolicy = scanner.Policy,
            file.Upload.Purpose,
            target.MediaType,
            upload.Digest,
            upload.Length
        });

        for (var generation = 0; ; generation++)
        {
            var anchor = await GetAnchorAsync(scope, $"{identity}:{generation}", file, upload, ct);
            if (anchor.State is FileLifecycle.Deleting or FileLifecycle.Deleted)
                continue;

            BlobScan? positive = null;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                if (anchor.State == FileLifecycle.Pending)
                {
                    var key = $"content/{anchor.Id:N}/{upload.Digest}";
                    var persisted = await WriteVerifiedAsync(key, target.MediaType, upload, ct);
                    var verdict = await ScanAsync(upload, target.Name ?? file.Upload.Name, ct);
                    if (verdict?.Verdict == ScanVerdict.Infected)
                        positive = verdict;
                    var now = clock.GetUtcNow();
                    var blob = new BlobVersion(anchor.Id, Storage.Identity, key, upload.Digest, upload.Length,
                        target.MediaType, now, ETag: persisted.ETag, VersionId: persisted.VersionId, Scan: verdict);
                    await metadata.ApplyAsync(new AttachVerifiedBlob(anchor.Id, Guid.NewGuid(), anchor.Revision, now, blob), ct);
                }
                else if (anchor.State == FileLifecycle.Available)
                {
                    var blob = anchor.Versions.Single(version => version.Id == anchor.ActiveBlobId);
                    if (positive is not null && blob.Scan?.Verdict != ScanVerdict.Infected)
                    {
                        await metadata.ApplyAsync(new QuarantineVerifiedBlob(anchor.Id, Guid.NewGuid(), anchor.Revision,
                            clock.GetUtcNow(), blob.Id, upload.Digest, positive), ct);
                        anchor = await metadata.FindAsync(anchor.Id, ct) ?? throw new FileOperationException(FileError.Unavailable);
                        continue;
                    }

                    var pin = ContentReference(file.Id, target.Id);
                    var result = await metadata.ApplyAsync(
                        new AddReference(anchor.Id, Guid.NewGuid(), anchor.Revision, clock.GetUtcNow(), pin), ct);
                    if (result.Outcome == MetadataOutcome.Applied)
                        return blob with { Id = target.Id, ContentAnchorId = anchor.Id, Name = target.Name, Title = target.Title };
                }
                else
                {
                    break;
                }

                anchor = await metadata.FindAsync(anchor.Id, ct) ?? throw new FileOperationException(FileError.Unavailable);
            }

            if (anchor.State is not (FileLifecycle.Deleting or FileLifecycle.Deleted))
                throw new FileOperationException(FileError.Conflict);
        }
    }

    internal static string AnchorScope(string scope) => $"\u0000filemanager:{scope}";

    internal static HostReference ContentReference(Guid fileId, Guid targetId) =>
        new(ContentReferenceKind, fileId.ToString("N"), targetId.ToString("N"));

    private async Task<FileSnapshot> GetAnchorAsync(string scope, string identity, FileSnapshot file,
        VerifiedUpload upload, CancellationToken ct)
    {
        var existing = await metadata.FindUploadAsync(scope, identity, ct);
        if (existing is not null)
            return existing;

        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var session = new UploadSession(scope, identity, file.Upload.Purpose, upload.Digest, DateTimeOffset.MaxValue,
            IsContentAnchor: true);
        await metadata.ApplyAsync(new ClaimUpload(id, Guid.NewGuid(), now, session), ct);

        return await metadata.FindUploadAsync(scope, identity, ct) ??
            throw new FileOperationException(FileError.Conflict);
    }

    private async Task<BlobScan?> ScanAsync(VerifiedUpload upload, string name, CancellationToken ct)
    {
        upload.Stream.Position = 0;
        return await scanner.ScanAsync(upload.Stream, name, ct);
    }

    private async Task<StoredObject> WriteVerifiedAsync(string key, string mediaType, VerifiedUpload upload, CancellationToken ct)
    {
        upload.Stream.Position = 0;
        await Storage.PutAsync(key, upload.Stream, upload.Length, mediaType, ct);
        var persisted = await Storage.StatAsync(key, ct);
        if (persisted is null || persisted.Length != upload.Length)
            throw new FileOperationException(FileError.LengthMismatch);

        await using var saved = await Storage.OpenAsync(key, expected: persisted, cancellationToken: ct);
        var digest = await SHA256.HashDataAsync(saved.Content, ct);
        if (!Convert.ToHexString(digest).Equals(upload.Digest, StringComparison.Ordinal))
            throw new FileOperationException(FileError.DigestMismatch);

        return persisted;
    }
}