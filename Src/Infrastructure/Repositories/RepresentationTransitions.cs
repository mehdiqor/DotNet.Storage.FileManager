namespace FileManager.Infrastructure.Repositories;

internal static class RepresentationTransitions
{
    internal static FileSnapshot? PublishStored(FileSnapshot file, PublishStoredRepresentation command)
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
            work = work.Add(new MetadataWork(command.OperationId, MetadataWorkKind.RetireRepresentation, deadline, TargetBlob: source.Id));

        return file with
        {
            Versions = file.Versions.Add(updated),
            ActiveBlobId = command.Slot == RepresentationSlot.Main ? updated.Id : file.ActiveBlobId,
            ThumbnailBlobId = command.Slot == RepresentationSlot.Thumbnail ? updated.Id : file.ThumbnailBlobId,
            Work = ScanTransitions.AddWork(file with { Work = work }, updated, command.At)
        };
    }

    internal static FileSnapshot? Retire(FileSnapshot file, FinishRetirement command)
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

    internal static FileSnapshot? SetBlob(FileSnapshot file, BlobVersion blob)
    {
        if (file.Versions.Any(version => version.Id == blob.Id ||
                                      (version.Store == blob.Store && version.Key == blob.Key)))
            return null;

        return file with
        {
            Versions = file.Versions.Add(blob with { PreviousBlobId = file.ActiveBlobId }),
            Work = ScanTransitions.AddWork(file, blob, blob.VerifiedAt),
            ActiveBlobId = blob.Id,
            State = FileLifecycle.Available
        };
    }
}