namespace FileManager.Infrastructure.Repositories;

public sealed record BeginUploadBatch(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, UploadBatch Batch)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);