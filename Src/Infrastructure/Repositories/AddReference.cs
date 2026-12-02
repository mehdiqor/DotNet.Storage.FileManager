namespace FileManager.Infrastructure.Repositories;

public sealed record AddReference(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, HostReference Reference)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);