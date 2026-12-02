using FileManager.Application.Contracts.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Framework.Extensions.Uploads;

internal static class UploadBatchExtensions
{
    extension(UploadBatch batch)
    {
        internal UploadSessionRes ToResponse(Guid fileId, IReadOnlyDictionary<Guid, Uri> links)
        {
            return new UploadSessionRes(fileId,
                batch.Id,
                batch.ExpiresAt,
                [
                    .. batch.Targets.Select(target => new UploadTargetRes(
                        target.Id,
                        target.Slot,
                        target.MediaType,
                        links.GetValueOrDefault(target.Id),
                        target.PublishedBlobId.HasValue))
                ],
                batch.Canceled);
        }
    }
}