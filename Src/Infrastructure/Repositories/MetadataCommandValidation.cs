using FileManager.Application.Contracts;

namespace FileManager.Infrastructure.Repositories;

internal static class MetadataCommandValidation
{
    internal static void Validate(MetadataCommand command)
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
                MetadataTransitions.UploadKey(claim.Session.OwnerScope, claim.Session.IdempotencyKey);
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