using FileManager.Domain.Entities;

namespace FileManager.Application.Extensions;

internal static class FileMetadataExtensions
{
    extension(FileMetadata file)
    {
        public FileInfoRes ToResponse() => new(
            file.Id, file.FileName, file.ContentType, file.Size, file.StorageKey,
            file.Provider, file.Hash, file.Status, new DateTimeOffset(file.UploadedAt, TimeSpan.Zero));
    }
}