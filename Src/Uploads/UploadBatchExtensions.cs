using FileManager.Persistence;

namespace FileManager.Uploads;

internal static class UploadBatchExtensions
{
    extension(UploadBatch batch)
    {
        internal UploadSessionRes ToResponse(Guid fileId, IReadOnlyDictionary<Guid, Uri> links) =>
            new(fileId, batch.Id, batch.ExpiresAt, batch.Targets.Select(target => new UploadTargetRes(
                target.Id, target.Slot, target.MediaType, links.GetValueOrDefault(target.Id), target.PublishedBlobId.HasValue)).ToArray());
    }
}

internal static class UploadTargetStateExtensions
{
    extension(UploadTargetState target)
    {
        internal UploadCompletionRes ToResponse(Guid fileId, Guid blobId) => new(fileId, target.Slot, blobId);
    }
}