namespace FileManager.Infrastructure.Repositories;

public sealed record ScheduleWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, MetadataWorkKind Kind, DateTimeOffset NotBefore)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);