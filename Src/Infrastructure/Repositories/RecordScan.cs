namespace FileManager.Infrastructure.Repositories;

public sealed record RecordScan(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid BlobId, Guid LeaseId,
    BlobScan Scan, DateTimeOffset RetryAt) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);