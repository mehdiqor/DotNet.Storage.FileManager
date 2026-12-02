using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Services.Files;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Framework.Extensions.Files;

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

        internal FileRes ToResponse(BlobScan? scan, BlobScan? thumbnailScan, IFileLinkResolver? links)
        {
            var main = file.GetRepresentation(RepresentationSlot.Main);
            var thumbnail = file.GetRepresentation(RepresentationSlot.Thumbnail);
            return new FileRes(file.Id, file.Upload.Name, file.Upload.Title, file.Upload.Purpose, file.State,
                file.CreatedAt, file.Revision, main?.ContentType, main?.Length,
                CanExpose(scan) ? main?.ToMini(file.Id, file.Upload.Name, RepresentationSlot.Main, links) : null,
                CanExpose(thumbnailScan) ? thumbnail?.ToMini(file.Id, file.Upload.Name, RepresentationSlot.Thumbnail, links) : null,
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