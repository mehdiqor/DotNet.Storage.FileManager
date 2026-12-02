using System.Security.Cryptography;
using System.Text.Json;

namespace FileManager.Infrastructure.Repositories;

/// <summary>
/// Shared rules a provider can apply after loading the snapshot. The adapter owns atomicity,
/// durable replay, uniqueness and translating contention into a conflict.
/// </summary>
public static class MetadataTransitions
{
    /// <summary>Produces a deterministic fingerprint for a replay journal.</summary>
    public static string Fingerprint(MetadataCommand command) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Format = 1,
            Kind = command.GetType().Name,
            Intent = JsonSerializer.SerializeToElement(command, command.GetType())
        })));

    /// <summary>Produces the ordinal, unambiguous index key for the scoped upload claim.</summary>
    public static string UploadKey(string ownerScope, string idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScope);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        return KeyForPair(ownerScope, idempotencyKey);
    }

    /// <summary>Returns the canonical database key for ordinal owner scoping.</summary>
    /// <summary>Identifies a host slot consistently across storage providers.</summary>
    public static string ReferenceKey(string ownerScope, HostReference reference) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { ownerScope, reference })));

    public static string ScopeKey(string ownerScope) => UploadKey(ownerScope, "filemanager:owner");

    /// <summary>Preserves the original upload claim when a file moves to a different owner.</summary>
    public static string UploadLookupKey(UploadSession upload) =>
        UploadKey(upload.OriginalOwnerScope ?? upload.OwnerScope, upload.IdempotencyKey);

    /// <summary>Produces the unique identity of a physical object location.</summary>
    public static string BlobLocationKey(BlobVersion blob) => KeyForPair(blob.Store, blob.Key);

    /// <summary>
    /// Returns the next snapshot, or null with an outcome that leaves the store unchanged.
    /// Invalid command data raises an argument exception.
    /// </summary>
    public static (MetadataResult Result, FileSnapshot? Next) Apply(FileSnapshot? current, MetadataCommand command)
    {
        MetadataCommandValidation.Validate(command);

        if (command is ClaimUpload claim)
        {
            if (current is not null)
                return (new MetadataResult(MetadataOutcome.Conflict, current.Id, current.Revision), null);

            var created = new FileSnapshot(claim.FileId, 1, claim.At, FileLifecycle.Pending,
                claim.Session, null, [], [], [])
            {
                Uploads = claim.Batch is { } batch ? [batch] : []
            };
            return (new MetadataResult(MetadataOutcome.Applied, created.Id, created.Revision), created);
        }

        if (current is null)
            return (new MetadataResult(MetadataOutcome.Missing, command.FileId), null);

        if (current.Revision != command.ExpectedRevision)
            return (new MetadataResult(MetadataOutcome.Conflict, current.Id, current.Revision), null);

        var next = command switch
        {
            AttachVerifiedBlob attach when current.State == FileLifecycle.Pending &&
                attach.At < current.Upload.ExpiresAt => RepresentationTransitions.SetBlob(current, attach.Blob),
            SwitchRepresentation replace when current.State == FileLifecycle.Available =>
                RepresentationTransitions.SetBlob(current, replace.Blob),
            PublishStoredRepresentation stored => RepresentationTransitions.PublishStored(current, stored),
            FinishRetirement retired => RepresentationTransitions.Retire(current, retired),
            BeginUploadBatch begin => UploadTransitions.Begin(current, begin),
            CancelUploadBatch cancel => UploadTransitions.Cancel(current, cancel),
            PublishUploadTarget publish => UploadTransitions.Publish(current, publish),
            RejectUploadTarget reject => UploadTransitions.Reject(current, reject),
            EditFileMetadata edit when current.State is FileLifecycle.Pending or FileLifecycle.Available &&
                !current.Upload.IsContentAnchor =>
                current with { Upload = current.Upload with { Name = edit.Name, Title = edit.Title } },
            AddReference add when current.State == FileLifecycle.Available =>
                current.References.Contains(add.Reference) ? current :
                current with { References = current.References.Add(add.Reference) },
            RemoveReference remove when current.State == FileLifecycle.Available =>
                current with { References = current.References.Remove(remove.Reference) },
            RequestDeletion delete => WorkTransitions.RequestDelete(current, delete),
            TransferOwnership transfer when current.State == FileLifecycle.Available && !current.Upload.IsContentAnchor &&
                current.References.IsEmpty && !UploadTransitions.HasOpenUpload(current, transfer.At) =>
                current with
                {
                    Upload = current.Upload with
                    {
                        OwnerScope = transfer.DestinationScope,
                        OriginalOwnerScope = current.Upload.OriginalOwnerScope ?? current.Upload.OwnerScope
                    }
                },
            ScheduleWork schedule => WorkTransitions.Schedule(current, schedule),
            ClaimWork claimWork => WorkTransitions.Lease(current, claimWork),
            ReleaseWork release => WorkTransitions.Release(current, release),
            RenewScanLease renewal => ScanTransitions.RenewScan(current, renewal),
            RecordScan scan => ScanTransitions.CompleteScan(current, scan),
            QuarantineVerifiedBlob quarantine => ScanTransitions.Quarantine(current, quarantine),
            _ => null
        };

        if (next is null)
            return (new MetadataResult(MetadataOutcome.Blocked, current.Id, current.Revision), null);

        next = next with { Revision = checked(current.Revision + 1) };
        return (new MetadataResult(MetadataOutcome.Applied, next.Id, next.Revision), next);
    }

    private static string KeyForPair(string first, string second) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { first, second })));

    /// <summary>Returns the newly introduced immutable blob, when a command carries one.</summary>
    public static BlobVersion? NewBlob(MetadataCommand command) => command switch
    {
        AttachVerifiedBlob attach => attach.Blob,
        SwitchRepresentation replace => replace.Blob,
        PublishUploadTarget publish => publish.Blob,
        PublishStoredRepresentation publish => publish.Blob,
        _ => null
    };
}