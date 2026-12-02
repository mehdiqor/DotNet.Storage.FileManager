using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;

namespace FileManager.Application.Interfaces.Uploads;

/// <summary>Upload operations. Callers retain ownership of input streams.</summary>
public interface IFileUploads
{
    Task<UploadCompletionRes> UploadAsync(
        FileActor actor,
        StreamUpload request,
        CancellationToken cancellationToken = default);

    /// <summary>Uploads main and optional thumbnail bytes. Each representation is published independently.</summary>
    Task<IReadOnlyList<UploadCompletionRes>> UploadRepresentationsAsync(
        FileActor actor,
        StreamUpload request,
        CancellationToken cancellationToken = default);

    /// <summary>Replaces selected representations with streams. Replay the same session ID and bytes after interruption.</summary>
    Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
        FileActor actor,
        Guid fileId,
        StreamReplacement request,
        CancellationToken cancellationToken = default);

    Task<UploadSessionRes> BeginAsync(
        FileActor actor,
        DirectUpload request,
        CancellationToken cancellationToken = default);

    Task<UploadSessionRes> BeginReplacementAsync(
        FileActor actor,
        Guid fileId,
        ReplaceUpload request,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the current direct upload state and links for unfinished targets.</summary>
    Task<UploadSessionRes> GetSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    /// <summary>Stops publication of unfinished targets. An already issued link remains valid until its provider expiry.</summary>
    Task CancelSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task<UploadCompletionRes> CompleteAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        Guid targetId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default);

    /// <summary>Completes a target after the host authenticates the storage notification.</summary>
    Task<UploadCompletionRes> AcceptNotificationAsync(
        FileActor actor,
        UploadNotice notice,
        CancellationToken cancellationToken = default);

    Task EditAsync(
        FileActor actor,
        Guid fileId,
        FileMetadataEdit request,
        CancellationToken cancellationToken = default);

    Task<UploadReconciliationResult> ReconcileAsync(
        FileActor actor,
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);
}