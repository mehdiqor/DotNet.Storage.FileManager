using FileManager.Application.DTOs;
using FileManager.Domain.Exceptions;
using FileManager.Persistence;

namespace FileManager.Files;

internal static class FileSnapshotExtensions
{
    extension(FileSnapshot file)
    {
        internal BlobVersion? GetRepresentation(RepresentationSlot slot) => slot switch
        {
            RepresentationSlot.Main => file.Versions.FirstOrDefault(blob => blob.Id == file.ActiveBlobId),
            RepresentationSlot.Thumbnail => file.Versions.FirstOrDefault(blob => blob.Id == file.ThumbnailBlobId),
            _ => throw new FileOperationException(FileError.InvalidRequest)
        };

        internal FileRes ToResponse(BlobScan? scan, BlobScan? thumbnailScan)
        {
            var main = file.GetRepresentation(RepresentationSlot.Main);
            var thumbnail = file.GetRepresentation(RepresentationSlot.Thumbnail);
            return new(file.Id, file.Upload.Name, file.Upload.Title, file.Upload.Purpose, file.State,
                file.CreatedAt, file.Revision, main?.ContentType, main?.Length,
                CanExpose(scan) ? main?.ToMini(file.Id, file.Upload.Name, RepresentationSlot.Main) : null,
                CanExpose(thumbnailScan) ? thumbnail?.ToMini(file.Id, file.Upload.Name, RepresentationSlot.Thumbnail) : null,
                scan?.Verdict ?? ScanVerdict.Disabled, scan?.Reason,
                thumbnail is null ? null : thumbnailScan?.Verdict ?? ScanVerdict.Disabled);
        }

        internal FileDownload ToDownload(
            BlobVersion blob, StorageRead read, ObjectRange? range, RepresentationSlot representation) =>
            new(read, blob.DownloadName(file.Upload.Name, representation), blob.ContentType, blob.Length, range);
    }

    internal static bool CanExpose(BlobScan? scan) =>
        scan?.Verdict is not (ScanVerdict.Pending or ScanVerdict.Infected) && scan?.Reason != ScanReason.InputLimit;
}

internal static class BlobVersionExtensions
{
    extension(BlobVersion blob)
    {
        internal FileMiniRes ToMini(Guid fileId, string name, RepresentationSlot slot) =>
            new(fileId, $"/files/{fileId:D}/content?representation={slot}", blob.DownloadName(name, slot));

        internal string DownloadName(string name, RepresentationSlot slot)
        {
            if (slot == RepresentationSlot.Main)
                return name;

            var extension = blob.ContentType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                _ => ".bin"
            };
            return $"{Path.GetFileNameWithoutExtension(name)}-thumbnail{extension}";
        }
    }
}