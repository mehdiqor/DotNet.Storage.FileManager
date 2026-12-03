using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Domain.Entities;

namespace FileManager.Framework.Extensions;

internal static class CatalogFileExtensions
{
    extension(CatalogFile file)
    {
        internal FileRes ToResponse() => new(file.Id, file.Main?.Name ?? file.Name, file.Main?.Title ?? file.Title,
            file.Purpose, file.State, file.CreatedAt, file.Revision, file.Main?.MediaType, file.Main?.Object.Length,
            file.Main?.ToMini(file.Id, file.Name, file.Title),
            file.Thumbnail?.ToMini(file.Id, file.Name, null),
            file.Main?.Scan?.Verdict ?? ScanVerdict.Disabled, file.Main?.Scan?.Reason, file.Thumbnail?.Scan?.Verdict);

        internal FileDownload ToDownload(Representation representation, StorageRead read, ObjectRange? range) =>
            new(read, representation.Name ?? file.Name, representation.MediaType, representation.Object.Length, range);
    }
}