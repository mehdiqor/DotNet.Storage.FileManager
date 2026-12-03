using FilePorter.Application.Contracts.Uploads;
using FilePorter.Domain.Entities;

namespace FilePorter.Framework.Extensions;

internal static class UploadSessionExtensions
{
    extension(UploadSession session)
    {
        internal UploadSessionRes ToResponse(IReadOnlyDictionary<Guid, Uri> links) =>
            new(
                session.FileId,
                session.Id,
                session.ExpiresAt,
                session.Targets().Select(target => target.ToResponse(links.GetValueOrDefault(target.Id))).ToArray(),
                session.Canceled);
    }
}