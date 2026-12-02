namespace FileManager.Infrastructure.Repositories;

public sealed record AttachVerifiedBlob(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, BlobVersion Blob)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);