namespace FileManager.Infrastructure.Repositories;

internal static class UploadTransitions
{
    internal static FileSnapshot? Publish(FileSnapshot file, PublishUploadTarget command)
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
            Work = ScanTransitions.AddWork(file, blob, command.At),
            ActiveBlobId = target.Slot == RepresentationSlot.Main ? command.Blob.Id : file.ActiveBlobId,
            ThumbnailBlobId = target.Slot == RepresentationSlot.Thumbnail ? command.Blob.Id : file.ThumbnailBlobId,
            State = target.Slot == RepresentationSlot.Main ? FileLifecycle.Available : file.State
        };
    }

    internal static FileSnapshot? Cancel(FileSnapshot file, CancelUploadBatch command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            return null;

        var batch = file.Uploads.FirstOrDefault(value => value.Id == command.BatchId && value.Direct);
        if (batch is null)
            return null;

        return file with { Uploads = file.Uploads.Replace(batch, batch with { Canceled = true }) };
    }

    internal static FileSnapshot? Reject(FileSnapshot file, RejectUploadTarget command)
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

    internal static bool HasOpenUpload(FileSnapshot file, DateTimeOffset at) =>
        file.Uploads.Any(batch => !batch.Canceled && batch.ExpiresAt > at &&
            batch.Targets.Any(target => target.PublishedBlobId is null));

    internal static FileSnapshot? Begin(FileSnapshot file, BeginUploadBatch command)
    {
        if (file.State != FileLifecycle.Available || file.Upload.IsContentAnchor)
            return null;

        var duplicateSession = file.Uploads.Any(batch => batch.Id == command.Batch.Id);
        if (duplicateSession || HasOpenUpload(file, command.At))
            return null;

        return file with { Uploads = file.Uploads.Add(command.Batch) };
    }
}