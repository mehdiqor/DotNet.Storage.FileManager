using FileManager.Application.Contracts;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Events;

/// <summary>Maps a committed metadata mutation to its transport-neutral envelope.</summary>
public static class LifecycleEvents
{
    public static MetadataEvent? From(MetadataCommand command, FileSnapshot next)
    {
        if (command.Event is { } supplied)
            return supplied with { Sequence = next.Revision };

        if (next.Upload.IsContentAnchor && command is not (RecordScan or QuarantineVerifiedBlob))
            return null;

        var kind = command switch
        {
            QuarantineVerifiedBlob => "RepresentationQuarantined",
            RecordScan { Scan.Verdict: ScanVerdict.Infected } => "RepresentationQuarantined",
            RecordScan { Scan.Verdict: ScanVerdict.Clean } => "RepresentationScanned",
            RecordScan { Scan.Verdict: ScanVerdict.Unscanned } => null,
            RejectUploadTarget => "UploadRejected",
            ClaimUpload => "UploadStarted",
            BeginUploadBatch => "UploadStarted",
            PublishUploadTarget => "RepresentationValidated",
            AttachVerifiedBlob => "FileAvailable",
            SwitchRepresentation => "RepresentationUpdated",
            PublishStoredRepresentation { PreserveBytes: true } => "RepresentationMigrated",
            PublishStoredRepresentation => "RepresentationUpdated",
            FinishRetirement => "RepresentationRetired",
            EditFileMetadata => "FileUpdated",
            TransferOwnership => "OwnershipTransferred",
            AddReference => "ReferenceAdded",
            RemoveReference => "ReferenceRemoved",
            RequestDeletion => "DeletionRequested",
            ReleaseWork { Completed: true } when next.State == FileLifecycle.Deleted => "FileDeleted",
            _ => null
        };
        if (kind is null)
            return null;

        var available = command is PublishUploadTarget && next.State == FileLifecycle.Available;
        var blob = MetadataTransitions.NewBlob(command);
        var (checkedBlob, verdict) = command switch
        {
            RecordScan scan => (scan.BlobId, scan.Scan),
            QuarantineVerifiedBlob positive => (positive.BlobId, positive.Scan),
            _ => (blob?.Id, blob?.Scan)
        };

        return new MetadataEvent(command.OperationId, kind, 1, next.Id, checkedBlob ?? next.ActiveBlobId,
            command.At, Sequence: next.Revision, Scope: next.Upload.IsContentAnchor ? null : next.Upload.OwnerScope,
            Available: verdict?.Verdict == ScanVerdict.Infected ? false : available ? true : null,
            ScanVerdict: verdict?.Verdict, ScanReason: verdict?.Reason, ContentId: blob?.ContentAnchorId ?? checkedBlob);
    }
}