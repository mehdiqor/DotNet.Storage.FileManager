namespace FileManager.Infrastructure.Repositories;

public sealed record RenewScanLease(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid BlobId, Guid LeaseId,
    DateTimeOffset Until) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);