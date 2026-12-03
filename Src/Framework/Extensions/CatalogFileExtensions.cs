using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Files;
using FilePorter.Domain.Entities;

namespace FilePorter.Framework.Extensions;

internal static class CatalogFileExtensions
{
    extension(CatalogFile file)
    {
        internal FileRes ToResponse() => new(
            file.Id,
            file.Main?.Name ?? file.Name,
            file.Main?.Title ?? file.Title,
            file.Purpose,
            file.State,
            file.CreatedAt,
            file.Revision,
            file.Main?.MediaType,
            file.Main?.Object.Length,
            file.Main?.ToMini(file.Id, file.Name, file.Title),
            file.Thumbnail?.ToMini(file.Id, file.Name, null),
            file.Main?.Scan?.Verdict ?? ScanVerdict.Disabled,
            file.Main?.Scan?.Reason,
            file.Thumbnail?.Scan?.Verdict);

        internal FileDownload ToDownload(Representation representation, StorageRead read, ObjectRange? range) =>
            new(
                read,
                representation.Name ?? file.Name,
                representation.MediaType,
                representation.Object.Length,
                range);
    }
}