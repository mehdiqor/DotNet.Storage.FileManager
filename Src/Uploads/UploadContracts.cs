using FileManager.Persistence;

namespace FileManager.Uploads;

public sealed record UploadContent(string MediaType, long? DeclaredLength = null, string? Sha256 = null);

public sealed record StreamUpload(
    string IdempotencyKey, string Purpose, string Name, Stream Content, UploadContent Upload, string? Title = null);

public sealed record DirectUpload(
    string IdempotencyKey, string Purpose, string Name, UploadContent Main,
    UploadContent? Thumbnail = null, string? Title = null);

public sealed record FileMetadataEdit(Guid OperationId, long ExpectedRevision, DateTimeOffset OccurredAt,
    string Name, string? Title = null);

public sealed record ReplaceUpload(Guid SessionId, UploadContent? Main = null, UploadContent? Thumbnail = null);

public sealed record UploadNotice(string Store, Guid FileId, Guid SessionId, Guid TargetId, string Key, string Version);

public sealed record UploadTargetRes(
    Guid Id, RepresentationSlot Slot, string MediaType, Uri? Url, bool Published);

public sealed record UploadSessionRes(Guid FileId, Guid SessionId, DateTimeOffset ExpiresAt,
    IReadOnlyList<UploadTargetRes> Targets);

public sealed record UploadReconciliationResult(int Completed, Guid? Cursor);

public sealed record UploadCompletionRes(Guid FileId, RepresentationSlot Slot, Guid BlobId);

/// <summary>Upload operations. Callers retain ownership of input streams.</summary>
public interface IFileUploads
{
    Task<UploadCompletionRes> UploadAsync(FileActor actor, StreamUpload request, CancellationToken cancellationToken = default);
    Task<UploadSessionRes> BeginAsync(FileActor actor, DirectUpload request, CancellationToken cancellationToken = default);
    Task<UploadSessionRes> BeginReplacementAsync(FileActor actor, Guid fileId, ReplaceUpload request,
        CancellationToken cancellationToken = default);
    Task<UploadCompletionRes> CompleteAsync(FileActor actor, Guid fileId, Guid sessionId, Guid targetId,
        string? expectedVersion = null, CancellationToken cancellationToken = default);

    /// <summary>Completes a target after the host authenticates the storage notification.</summary>
    Task<UploadCompletionRes> AcceptNotificationAsync(FileActor actor, UploadNotice notice, CancellationToken cancellationToken = default);
    Task EditAsync(FileActor actor, Guid fileId, FileMetadataEdit request,
        CancellationToken cancellationToken = default);
    Task<UploadReconciliationResult> ReconcileAsync(FileActor actor, Guid? after = null, int limit = 100, CancellationToken cancellationToken = default);
}