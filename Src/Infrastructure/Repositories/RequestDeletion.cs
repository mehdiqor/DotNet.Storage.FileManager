namespace FileManager.Infrastructure.Repositories;

public sealed record RequestDeletion(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid WorkId, DateTimeOffset NotBefore)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);