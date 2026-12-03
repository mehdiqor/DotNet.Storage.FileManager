using FilePorter.Application.Contracts.Uploads;
using FilePorter.Domain.Entities;

namespace FilePorter.Framework.Extensions;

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