using FileManager.Application.Contracts.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Framework.Extensions.Uploads;

internal static class UploadTargetStateExtensions
{
    extension(UploadTargetState target)
    {
        internal UploadCompletionRes ToResponse(Guid fileId, Guid blobId) => new(fileId, target.Slot, blobId);
    }
}