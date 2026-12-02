namespace FileManager.Infrastructure.Repositories;

public sealed record ReleaseWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, Guid LeaseId, bool Completed)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);