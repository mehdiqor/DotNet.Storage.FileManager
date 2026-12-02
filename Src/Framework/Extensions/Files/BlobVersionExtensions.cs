using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Framework.Extensions.Files;

internal static class BlobVersionExtensions
{
    extension(BlobVersion blob)
    {
        internal FileMiniRes ToMini(Guid fileId, string name, RepresentationSlot slot, IFileLinkResolver? links) =>
            new(fileId, links?.Resolve(fileId, slot), blob.DownloadName(name, slot), blob.Title);

        internal string DownloadName(string name, RepresentationSlot slot)
        {
            var extension = blob.ContentType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                _ => MediaFormatCatalog.Extensions
                    .FirstOrDefault(entry => entry.Value == blob.ContentType).Key ?? ".bin"
            };
            if (slot == RepresentationSlot.Main)
            {
                if (!blob.Optimized || MediaFormatCatalog.Extensions.TryGetValue(Path.GetExtension(name), out var type) &&
                    type == blob.ContentType)
                    return name;

                return Path.ChangeExtension(name, extension);
            }

            return blob.Name is { } thumbnailName
                ? blob.Optimized ? Path.ChangeExtension(thumbnailName, extension) : thumbnailName
                : $"{Path.GetFileNameWithoutExtension(name)}-thumbnail{extension}";
        }
    }
}