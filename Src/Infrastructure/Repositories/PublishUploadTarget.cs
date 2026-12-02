namespace FileManager.Infrastructure.Repositories;

public sealed record PublishUploadTarget(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BatchId, Guid TargetId, BlobVersion Blob, string? ObjectVersion)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);