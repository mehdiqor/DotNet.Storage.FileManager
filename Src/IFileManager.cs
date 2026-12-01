using FileManager.Application.DTOs;
using FileManager.Domain.Enums;

namespace FileManager;

/// <summary>File operations for a trusted host. The host authorizes access before calling these operations.</summary>
/// <remarks>
/// Await each operation before reusing a scoped instance. Cancellation is cooperative and does not roll back
/// an already committed write. FileManager exceptions describe file lifecycle failures.
/// </remarks>
public interface IFileManager
{
    /// <summary>Uploads bytes. The compatibility adapter may dispose the supplied stream.</summary>
    Task<FileInfoRes> UploadAsync(UploadRequest request, CancellationToken cancellationToken = default);

    /// <summary>Allocates metadata and issues a time-limited direct upload URL.</summary>
    Task<Uri> GetUploadLinkAsync(PresignedUploadRequest request, CancellationToken cancellationToken = default);

    /// <summary>Opens an available file. The caller must dispose the returned stream.</summary>
    Task<Stream> OpenReadAsync(Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>Issues a time-limited link for an available file.</summary>
    Task<Uri> GetReadLinkAsync(Guid fileId, TimeSpan? expiresIn = null, CancellationToken cancellationToken = default);

    /// <summary>Returns metadata for the ID, or null if absent.</summary>
    Task<FileInfoRes?> FindAsync(Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>Returns metadata for the storage key, or null if absent.</summary>
    Task<FileInfoRes?> FindByKeyAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Returns one file matching the stored digest, or null if absent.</summary>
    Task<FileInfoRes?> FindByHashAsync(string hash, CancellationToken cancellationToken = default);

    /// <summary>Returns files in the requested lifecycle state.</summary>
    Task<IReadOnlyList<FileInfoRes>> ListByStatusAsync(FileStatus status, CancellationToken cancellationToken = default);

    /// <summary>Deletes a file by ID.</summary>
    Task DeleteAsync(Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>Deletes multiple files. Individual deletions may succeed before an error or cancellation.</summary>
    Task DeleteManyAsync(IEnumerable<Guid> fileIds, CancellationToken cancellationToken = default);
}