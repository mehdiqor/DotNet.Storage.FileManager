namespace FileManager.Infrastructure.Repositories;

public sealed record ClaimWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, Guid LeaseId, DateTimeOffset LeaseUntil)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);