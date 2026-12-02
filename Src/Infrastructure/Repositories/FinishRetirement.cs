namespace FileManager.Infrastructure.Repositories;

public sealed record FinishRetirement(Guid FileId, Guid OperationId, long ExpectedRevision,
    DateTimeOffset At, Guid WorkId, Guid LeaseId) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);