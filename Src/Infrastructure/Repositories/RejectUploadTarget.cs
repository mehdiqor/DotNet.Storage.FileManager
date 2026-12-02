namespace FileManager.Infrastructure.Repositories;

public sealed record RejectUploadTarget(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BatchId, Guid TargetId, string ObjectVersion) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);