using FileManager.Application.DTOs;
using FileManager.Application.Extensions;
using FileManager.Application.Interfaces;
using FileManager.Domain.Enums;

namespace FileManager.Application.Services;

internal sealed class LegacyFileManager(IFileService files) : IFileManager
{
    public async Task<FileInfoRes> UploadAsync(UploadRequest request, CancellationToken cancellationToken = default)
    {
        var file = await files.UploadFileAsync(request, cancellationToken);
        return file.ToResponse();
    }

    public async Task<Uri> GetUploadLinkAsync(
        PresignedUploadRequest request, CancellationToken cancellationToken = default) =>
        new(await files.GeneratePresignedUploadUrlAsync(request, cancellationToken));

    public async Task<Stream> OpenReadAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await files.DownloadFileAsync(fileId, cancellationToken);

    public async Task<Uri> GetReadLinkAsync(
        Guid fileId, TimeSpan? expiresIn = null, CancellationToken cancellationToken = default) =>
        new(await files.GeneratePresignedDownloadUrlAsync(fileId, expiresIn, cancellationToken));

    public async Task<FileInfoRes?> FindAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        (await files.GetFileMetadataAsync(fileId, cancellationToken))?.ToResponse();

    public async Task<FileInfoRes?> FindByKeyAsync(string key, CancellationToken cancellationToken = default) =>
        (await files.GetFileMetadataByKeyAsync(key, cancellationToken))?.ToResponse();

    public async Task<FileInfoRes?> FindByHashAsync(string hash, CancellationToken cancellationToken = default) =>
        (await files.GetFileMetadataByHashAsync(hash, cancellationToken))?.ToResponse();

    public async Task<IReadOnlyList<FileInfoRes>> ListByStatusAsync(
        FileStatus status, CancellationToken cancellationToken = default)
    {
        var matches = await files.GetFilesByStatusAsync(status, cancellationToken);
        return matches.Select(file => file.ToResponse()).ToArray();
    }

    public async Task DeleteAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await files.DeleteFileAsync(fileId, cancellationToken);

    public async Task DeleteManyAsync(IEnumerable<Guid> fileIds, CancellationToken cancellationToken = default) =>
        await files.DeleteFilesAsync(fileIds, cancellationToken);
}