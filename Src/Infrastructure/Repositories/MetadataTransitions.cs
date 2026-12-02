using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using FileManager.Application.Contracts;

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
        Validate(command);

        if (command is ClaimUpload claim)
        {
            if (current is not null)
                return (new(MetadataOutcome.Conflict, current.Id, current.Revision), null);

            var created = new FileSnapshot(claim.FileId, 1, claim.At, FileLifecycle.Pending,
                claim.Session, null, [], [], [])
            {
                Uploads = claim.Batch is { } batch ? [batch] : []
            };
            return (new(MetadataOutcome.Applied, created.Id, created.Revision), created);
        }

        if (current is null)
            return (new(MetadataOutcome.Missing, command.FileId), null);

        if (current.Revision != command.ExpectedRevision)
            return (new(MetadataOutcome.Conflict, current.Id, current.Revision), null);

        var next = command switch
        {
            AttachVerifiedBlob attach when current.State == FileLifecycle.Pending &&
                attach.At < current.Upload.ExpiresAt => SetBlob(current, attach.Blob),
            SwitchRepresentation replace when current.State == FileLifecycle.Available =>
                SetBlob(current, replace.Blob),
            PublishStoredRepresentation stored => PublishStored(current, stored),
            FinishRetirement retired => Retire(current, retired),
            BeginUploadBatch begin when current.State == FileLifecycle.Available && !current.Upload.IsContentAnchor &&
                current.Uploads.All(batch => batch.Id != begin.Batch.Id &&
                    (batch.Canceled || batch.ExpiresAt <= begin.At || batch.Targets.All(target => target.PublishedBlobId is not null))) =>
                current with { Uploads = current.Uploads.Add(begin.Batch) },
            CancelUploadBatch cancel => Cancel(current, cancel),
            PublishUploadTarget publish => Publish(current, publish),
            RejectUploadTarget reject => Reject(current, reject),
            EditFileMetadata edit when current.State is FileLifecycle.Pending or FileLifecycle.Available &&
                !current.Upload.IsContentAnchor =>
                current with { Upload = current.Upload with { Name = edit.Name, Title = edit.Title } },
            AddReference add when current.State == FileLifecycle.Available =>
                current.References.Contains(add.Reference) ? current :
                current with { References = current.References.Add(add.Reference) },
            RemoveReference remove when current.State == FileLifecycle.Available =>
                current with { References = current.References.Remove(remove.Reference) },
            RequestDeletion delete => RequestDelete(current, delete),
            TransferOwnership transfer when current.State == FileLifecycle.Available && !current.Upload.IsContentAnchor &&
                current.References.IsEmpty && !HasOpenUpload(current, transfer.At) =>
                current with
                {
                    Upload = current.Upload with
                    {
                        OwnerScope = transfer.DestinationScope,
                        OriginalOwnerScope = current.Upload.OriginalOwnerScope ?? current.Upload.OwnerScope
                    }
                },
            ScheduleWork schedule => Schedule(current, schedule),
            ClaimWork claimWork => Lease(current, claimWork),
            ReleaseWork release => Release(current, release),
            RenewScanLease renewal => RenewScan(current, renewal),
            RecordScan scan => CompleteScan(current, scan),
            QuarantineVerifiedBlob quarantine => Quarantine(current, quarantine),
            _ => null
        };

        if (next is null)
            return (new(MetadataOutcome.Blocked, current.Id, current.Revision), null);

        next = next with { Revision = checked(current.Revision + 1) };
        return (new(MetadataOutcome.Applied, next.Id, next.Revision), next);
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

    private static FileSnapshot? PublishStored(FileSnapshot file, PublishStoredRepresentation command)
    {
        var active = command.Slot == RepresentationSlot.Main ? file.ActiveBlobId : file.ThumbnailBlobId;
        var source = file.Versions.FirstOrDefault(blob => blob.Id == command.SourceBlobId);
        if (file.State != FileLifecycle.Available || file.Upload.IsContentAnchor ||
            active != command.SourceBlobId || source is null ||
            file.Versions.Any(blob => blob.Id == command.Blob.Id))
            return null;

        var work = file.Work;
        if (command.WorkId is { } id)
        {
            var lease = work.FirstOrDefault(value => value.Id == id && value.Kind == MetadataWorkKind.Optimize &&
                value.LeaseId == command.LeaseId && value.LeaseUntil > command.At);
            if (lease is null)
                return null;

            work = work.Remove(lease);
        }
        else if (!command.PreserveBytes)
        {
            return null;
        }

        if ((command.PreserveBytes && (source.ContentType != command.Blob.ContentType ||
                source.Sha256 != command.Blob.Sha256 || source.Length != command.Blob.Length)) ||
            (!command.PreserveBytes && (!command.Blob.Optimized || command.Blob.Length >= source.Length)))
            return null;

        var updated = command.Blob with { PreviousBlobId = source.Id };
        if (command.RetireAfter is { } deadline)
            work = work.Add(new(command.OperationId, MetadataWorkKind.RetireRepresentation, deadline, TargetBlob: source.Id));

        return file with
        {
            Versions = file.Versions.Add(updated),
            ActiveBlobId = command.Slot == RepresentationSlot.Main ? updated.Id : file.ActiveBlobId,
            ThumbnailBlobId = command.Slot == RepresentationSlot.Thumbnail ? updated.Id : file.ThumbnailBlobId,
            Work = AddScanWork(file with { Work = work }, updated, command.At)
        };
    }

    private static FileSnapshot? Retire(FileSnapshot file, FinishRetirement command)
    {
        var work = file.Work.FirstOrDefault(value => value.Id == command.WorkId && value.Kind == MetadataWorkKind.RetireRepresentation &&
            value.LeaseId == command.LeaseId && value.LeaseUntil > command.At);
        if (work?.TargetBlob is not { } target || file.State != FileLifecycle.Available ||
            target == file.ActiveBlobId || target == file.ThumbnailBlobId)
            return null;

        return file with
        {
            Versions = file.Versions.RemoveAll(blob => blob.Id == target),
            Work = file.Work.RemoveAll(item => item.Id == work.Id || (item.Kind == MetadataWorkKind.Scan && item.Id == target))
        };
    }

    private static FileSnapshot? Publish(FileSnapshot file, PublishUploadTarget command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available) ||
            file.Versions.Any(blob => blob.Id == command.Blob.Id))
            return null;

        var batch = file.Uploads.FirstOrDefault(value => value.Id == command.BatchId);
        var target = batch?.Targets.FirstOrDefault(value => value.Id == command.TargetId);
        if (batch is null || batch.Canceled || batch.ExpiresAt <= command.At || target is null ||
            target.PublishedBlobId is not null || target.MediaType != command.Blob.ContentType ||
            (target.DeclaredLength is { } length && length != command.Blob.Length) ||
            (target.DeclaredDigest is { } digest && !digest.Equals(command.Blob.Sha256, StringComparison.OrdinalIgnoreCase)))
            return null;

        var previous = target.Slot == RepresentationSlot.Main ? file.ActiveBlobId : file.ThumbnailBlobId;
        var blob = command.Blob with { PreviousBlobId = previous };
        var updated = target with { PublishedBlobId = command.Blob.Id, ObjectVersion = command.ObjectVersion };
        return file with
        {
            Uploads = file.Uploads.Replace(batch, batch with { Targets = batch.Targets.Replace(target, updated) }),
            Versions = file.Versions.Add(blob),
            Work = AddScanWork(file, blob, command.At),
            ActiveBlobId = target.Slot == RepresentationSlot.Main ? command.Blob.Id : file.ActiveBlobId,
            ThumbnailBlobId = target.Slot == RepresentationSlot.Thumbnail ? command.Blob.Id : file.ThumbnailBlobId,
            State = target.Slot == RepresentationSlot.Main ? FileLifecycle.Available : file.State
        };
    }

    private static FileSnapshot? Cancel(FileSnapshot file, CancelUploadBatch command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            return null;

        var batch = file.Uploads.FirstOrDefault(value => value.Id == command.BatchId && value.Direct);
        if (batch is null)
            return null;

        return file with { Uploads = file.Uploads.Replace(batch, batch with { Canceled = true }) };
    }

    private static FileSnapshot? Reject(FileSnapshot file, RejectUploadTarget command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available) ||
            string.IsNullOrWhiteSpace(command.ObjectVersion))
            return null;

        var batch = file.Uploads.FirstOrDefault(value => value.Id == command.BatchId);
        var target = batch?.Targets.FirstOrDefault(value => value.Id == command.TargetId);
        if (batch is null || batch.Canceled || batch.ExpiresAt <= command.At || target is null ||
            target.PublishedBlobId is not null || target.RejectedVersion == command.ObjectVersion)
            return null;

        var updated = target with { RejectedVersion = command.ObjectVersion };
        return file with { Uploads = file.Uploads.Replace(batch, batch with { Targets = batch.Targets.Replace(target, updated) }) };
    }

    private static FileSnapshot? SetBlob(FileSnapshot file, BlobVersion blob)
    {
        if (file.Versions.Any(version => version.Id == blob.Id ||
                                      (version.Store == blob.Store && version.Key == blob.Key)))
            return null;

        return file with
        {
            Versions = file.Versions.Add(blob with { PreviousBlobId = file.ActiveBlobId }),
            Work = AddScanWork(file, blob, blob.VerifiedAt),
            ActiveBlobId = blob.Id,
            State = FileLifecycle.Available
        };
    }

    private static ImmutableArray<MetadataWork> AddScanWork(
        FileSnapshot file, BlobVersion blob, DateTimeOffset at) =>
        blob.ContentAnchorId is null && blob.Scan?.Verdict is ScanVerdict.Unscanned or ScanVerdict.Pending
            ? file.Work.Add(new(blob.Id, MetadataWorkKind.Scan, at.AddSeconds(5)))
            : file.Work;

    private static FileSnapshot? RenewScan(FileSnapshot file, RenewScanLease command)
    {
        var work = ActiveScanLease(file, command.BlobId, command.LeaseId, command.At);
        if (work is null || command.Until <= work.LeaseUntil)
            return null;

        return file with { Work = file.Work.Replace(work, work with { LeaseUntil = command.Until }) };
    }

    private static FileSnapshot? CompleteScan(FileSnapshot file, RecordScan command)
    {
        var work = ActiveScanLease(file, command.BlobId, command.LeaseId, command.At);
        var version = file.Versions.FirstOrDefault(blob => blob.Id == command.BlobId);
        if (work is null || version?.Scan is not { } prior || prior.Policy != command.Scan.Policy ||
            prior.Verdict is not (ScanVerdict.Unscanned or ScanVerdict.Pending))
            return null;

        var pending = command.Scan.Verdict == ScanVerdict.Unscanned;
        return file with
        {
            Versions = file.Versions.Replace(version, version with { Scan = command.Scan }),
            Work = pending
                ? file.Work.Replace(work, work with
                {
                    LeaseId = null, LeaseUntil = null, NotBefore = command.RetryAt, Attempts = work.Attempts + 1
                })
                : file.Work.Remove(work)
        };
    }

    private static FileSnapshot? Quarantine(FileSnapshot file, QuarantineVerifiedBlob command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            return null;

        var version = file.Versions.FirstOrDefault(blob => blob.Id == command.BlobId && blob.ContentAnchorId is null);
        if (version is null || !string.Equals(version.Sha256, command.Sha256, StringComparison.OrdinalIgnoreCase) ||
            version.Scan?.Verdict == ScanVerdict.Infected ||
            (version.Scan is { } prior && prior.Policy != command.Scan.Policy))
            return null;

        return file with
        {
            Versions = file.Versions.Replace(version, version with { Scan = command.Scan }),
            Work = file.Work.RemoveAll(work => work.Kind == MetadataWorkKind.Scan && work.Id == version.Id)
        };
    }

    private static MetadataWork? ActiveScanLease(FileSnapshot file, Guid blobId, Guid lease, DateTimeOffset at) =>
        file.State is FileLifecycle.Available or FileLifecycle.Pending
            ? file.Work.FirstOrDefault(work => work.Kind == MetadataWorkKind.Scan && work.Id == blobId &&
                work.LeaseId == lease && work.LeaseUntil > at)
            : null;

    private static FileSnapshot? RequestDelete(FileSnapshot file, RequestDeletion command)
    {
        if (file.State is FileLifecycle.Deleted or FileLifecycle.Deleting || !file.References.IsEmpty ||
            file.Work.Any(work => work.LeaseUntil > command.At))
            return null;

        var notBefore = file.Uploads.Where(batch => batch.Direct).Select(batch => batch.ExpiresAt.AddMinutes(1))
            .Append(command.NotBefore).Max();
        var remaining = file.Work.RemoveAll(work => work.Kind == MetadataWorkKind.Cleanup);
        return file with
        {
            State = FileLifecycle.Deleting,
            Work = remaining.Add(new(command.WorkId, MetadataWorkKind.Cleanup, notBefore))
        };
    }

    private static bool HasOpenUpload(FileSnapshot file, DateTimeOffset at) =>
        file.Uploads.Any(batch => !batch.Canceled && batch.ExpiresAt > at &&
            batch.Targets.Any(target => target.PublishedBlobId is null));

    private static FileSnapshot? Schedule(FileSnapshot file, ScheduleWork command)
    {
        if (file.State is FileLifecycle.Deleted or FileLifecycle.Deleting ||
            file.Work.Any(work => work.Id == command.WorkId ||
                                  (work.Kind == MetadataWorkKind.Cleanup && command.Kind == work.Kind)))
            return null;

        return file with { Work = file.Work.Add(new(command.WorkId, command.Kind, command.NotBefore)) };
    }

    private static FileSnapshot? Lease(FileSnapshot file, ClaimWork command)
    {
        var work = file.Work.FirstOrDefault(item => item.Id == command.WorkId);

        if (work is null || work.NotBefore > command.At || work.LeaseUntil > command.At ||
            file.State == FileLifecycle.Deleted)
            return null;

        if (work.Kind == MetadataWorkKind.RetireRepresentation &&
            (work.TargetBlob is not { } target || file.ActiveBlobId == target || file.ThumbnailBlobId == target ||
             file.Work.Any(value => value.Kind == MetadataWorkKind.Scan && value.Id == target && value.LeaseUntil > command.At)))
            return null;

        if (work.Kind == MetadataWorkKind.Scan &&
            file.Work.Any(value => value.Kind == MetadataWorkKind.RetireRepresentation && value.TargetBlob == work.Id))
            return null;

        if (work.Kind == MetadataWorkKind.Cleanup)
        {
            if (file.References.Length > 0 ||
                (file.State == FileLifecycle.Pending && file.Upload.ExpiresAt > command.At) ||
                file.Work.Any(other => other.Id != work.Id && other.LeaseUntil > command.At))
                return null;

            file = file with { State = FileLifecycle.Deleting };
        }
        else if (file.State == FileLifecycle.Deleting)
        {
            return null;
        }

        return file with
        {
            Work = file.Work.Replace(work, work with { LeaseId = command.LeaseId, LeaseUntil = command.LeaseUntil })
        };
    }

    private static FileSnapshot? Release(FileSnapshot file, ReleaseWork command)
    {
        var work = file.Work.FirstOrDefault(item => item.Id == command.WorkId);

        if (work is null || work.LeaseId != command.LeaseId || work.LeaseUntil is not { } leaseUntil ||
            (leaseUntil <= command.At && (work.Kind != MetadataWorkKind.Optimize || command.Completed)) ||
            file.State == FileLifecycle.Deleted ||
            (file.State == FileLifecycle.Deleting && work.Kind != MetadataWorkKind.Cleanup))
            return null;

        if (!command.Completed)
            return file with { Work = file.Work.Replace(work, work with { LeaseId = null, LeaseUntil = null }) };

        if (work.Kind == MetadataWorkKind.RetireRepresentation)
            return null;

        if (work.Kind == MetadataWorkKind.Scan && file.Versions.Any(blob => blob.Id == work.Id && blob.Scan is not null))
            return null;

        if (work.Kind == MetadataWorkKind.Cleanup)
            return file with { State = FileLifecycle.Deleted, ActiveBlobId = null, ThumbnailBlobId = null, Work = [] };

        return file with { Work = file.Work.Remove(work) };
    }

    private static void Validate(MetadataCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.FileId == Guid.Empty || command.OperationId == Guid.Empty ||
            command.At.Offset != TimeSpan.Zero || command.ExpectedRevision < 0 ||
            (command is ClaimUpload ? command.ExpectedRevision != 0 : command.ExpectedRevision == 0))
            throw new ArgumentException("The command identity, UTC timestamp or revision is invalid.", nameof(command));

        if (command.Event is { } message &&
            (message.Id == Guid.Empty || message.FileId != command.FileId || message.SchemaVersion < 1 ||
             message.OccurredAt != command.At || message.OccurredAt.Offset != TimeSpan.Zero ||
             string.IsNullOrWhiteSpace(message.Kind)))
            throw new ArgumentException("The event must identify the command's file and UTC timestamp.", nameof(command));

        switch (command)
        {
            case ClaimUpload claim:
                UploadKey(claim.Session.OwnerScope, claim.Session.IdempotencyKey);
                ArgumentException.ThrowIfNullOrWhiteSpace(claim.Session.Name);
                ArgumentException.ThrowIfNullOrWhiteSpace(claim.Session.Purpose);
                if (claim.Session.ExpiresAt.Offset != TimeSpan.Zero || claim.Session.ExpiresAt <= claim.At)
                    throw new ArgumentException("The upload expiry must be after the claim in UTC.", nameof(command));
                if (claim.Batch is { } batch)
                {
                    ValidateBatch(batch, command.At);
                    if (batch.ExpiresAt != claim.Session.ExpiresAt ||
                        batch.Targets.All(target => target.Slot != RepresentationSlot.Main))
                        throw new ArgumentException("A new file requires a main target and consistent expiry.", nameof(command));
                }
                break;
            case BeginUploadBatch begin:
                ValidateBatch(begin.Batch, command.At);
                break;
            case PublishStoredRepresentation stored:
                ValidateBlob(stored.Blob, command.At);
                if (!Enum.IsDefined(stored.Slot) || stored.SourceBlobId == Guid.Empty ||
                    (stored.RetireAfter is { } due && (due.Offset != TimeSpan.Zero || due < command.At)))
                    throw new ArgumentException("Invalid representation switch.", nameof(command));
                break;
            case PublishUploadTarget publish:
                ValidateBlob(publish.Blob, command.At);
                break;
            case EditFileMetadata edit:
                ArgumentException.ThrowIfNullOrWhiteSpace(edit.Name);
                break;
            case AttachVerifiedBlob attach:
                ValidateBlob(attach.Blob, command.At);
                break;
            case SwitchRepresentation replace:
                ValidateBlob(replace.Blob, command.At);
                break;
            case AddReference add:
                ValidateReference(add.Reference);
                break;
            case RemoveReference remove:
                ValidateReference(remove.Reference);
                break;
            case TransferOwnership transfer:
                ArgumentException.ThrowIfNullOrWhiteSpace(transfer.DestinationScope);
                if (transfer.DestinationScope.Any(char.IsControl))
                    throw new ArgumentException("Invalid destination owner scope.", nameof(command));
                break;
            case RequestDeletion delete when delete.WorkId == Guid.Empty ||
                delete.NotBefore.Offset != TimeSpan.Zero || delete.NotBefore < delete.At:
            case QuarantineVerifiedBlob verified when verified.BlobId == Guid.Empty ||
                string.IsNullOrWhiteSpace(verified.Scan.Policy) || verified.Scan.Verdict != ScanVerdict.Infected ||
                verified.Scan.CheckedAt.Offset != TimeSpan.Zero || verified.Scan.CheckedAt > verified.At:
            case RecordScan scan when scan.BlobId == Guid.Empty || scan.LeaseId == Guid.Empty ||
                scan.Scan.Verdict is not (ScanVerdict.Unscanned or ScanVerdict.Clean or ScanVerdict.Infected) ||
                scan.Scan.CheckedAt.Offset != TimeSpan.Zero || scan.Scan.CheckedAt > scan.At ||
                scan.RetryAt.Offset != TimeSpan.Zero || scan.RetryAt < scan.At:
            case RenewScanLease renew when renew.BlobId == Guid.Empty || renew.LeaseId == Guid.Empty ||
                renew.Until.Offset != TimeSpan.Zero || renew.Until <= renew.At:
            case ScheduleWork schedule when schedule.WorkId == Guid.Empty ||
                !Enum.IsDefined(schedule.Kind) || schedule.NotBefore.Offset != TimeSpan.Zero:
            case ClaimWork lease when lease.WorkId == Guid.Empty || lease.LeaseId == Guid.Empty ||
                lease.LeaseUntil.Offset != TimeSpan.Zero || lease.LeaseUntil <= lease.At:
            case ReleaseWork release when release.WorkId == Guid.Empty || release.LeaseId == Guid.Empty:
                throw new ArgumentException("Work identity or lease is invalid.", nameof(command));
        }
    }

    private static void ValidateBatch(UploadBatch batch, DateTimeOffset at)
    {
        if (batch.Id == Guid.Empty || batch.ExpiresAt.Offset != TimeSpan.Zero || batch.ExpiresAt <= at ||
            batch.Targets.Length is < 1 or > 2 || batch.Targets.Select(target => target.Slot).Distinct().Count() != batch.Targets.Length ||
            batch.Targets.Select(target => target.Id).Distinct().Count() != batch.Targets.Length ||
            batch.Targets.Any(target => target.Id == Guid.Empty || !Enum.IsDefined(target.Slot) ||
                string.IsNullOrWhiteSpace(target.MediaType) || target.DeclaredLength <= 0 ||
                target.PublishedBlobId is not null || target.ObjectVersion is not null))
            throw new ArgumentException("Invalid upload targets or expiry.", nameof(batch));
    }

    private static void ValidateReference(HostReference reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.RecordId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Slot);
    }

    private static void ValidateBlob(BlobVersion blob, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blob.Store);
        ArgumentException.ThrowIfNullOrWhiteSpace(blob.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(blob.ContentType);

        if (blob.Scan is { } scan && (string.IsNullOrWhiteSpace(scan.Policy) ||
            scan.CheckedAt.Offset != TimeSpan.Zero || scan.CheckedAt > at || !Enum.IsDefined(scan.Verdict)))
            throw new ArgumentException("Invalid representation scan metadata.", nameof(blob));

        if (blob.Id == Guid.Empty || blob.Length < 0 || blob.VerifiedAt.Offset != TimeSpan.Zero ||
            blob.VerifiedAt > at || blob.Sha256.Length != 64 || !blob.Sha256.All(Uri.IsHexDigit))
            throw new ArgumentException("The verified blob is invalid.", nameof(blob));
    }
}