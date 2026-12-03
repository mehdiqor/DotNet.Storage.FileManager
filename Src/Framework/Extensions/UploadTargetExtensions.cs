using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Entities;

namespace FileManager.Framework.Extensions;

internal static class UploadTargetExtensions
{
    extension(UploadTarget target)
    {
        internal UploadTargetRes ToResponse(Uri? link) =>
            new(target.Id, target.Slot, target.Content.MediaType, link, target.Published is not null);

        internal UploadCompletionRes ToCompletion(Guid fileId, Guid representationId) =>
            new(fileId, target.Slot, representationId);
    }
}