using FileManager.Persistence;

namespace FileManager.Events;

/// <summary>Maps a committed metadata mutation to its transport-neutral envelope.</summary>
public static class LifecycleEvents
{
    public static MetadataEvent? From(MetadataCommand command, FileSnapshot next)
    {
        if (command.Event is { } supplied)
            return supplied with { Sequence = next.Revision };

        if (next.Upload.IsContentAnchor)
            return null;

        var kind = command switch
        {
            RejectUploadTarget => "UploadRejected",
            ClaimUpload => "UploadStarted",
            BeginUploadBatch => "UploadStarted",
            PublishUploadTarget => "RepresentationValidated",
            AttachVerifiedBlob => "FileAvailable",
            SwitchRepresentation => "RepresentationUpdated",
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
        return new(command.OperationId, kind, 1, next.Id, MetadataTransitions.NewBlob(command)?.Id ?? next.ActiveBlobId,
            command.At, Sequence: next.Revision, Scope: next.Upload.OwnerScope, Available: available ? true : null);
    }
}