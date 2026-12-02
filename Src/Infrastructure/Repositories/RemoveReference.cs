namespace FileManager.Infrastructure.Repositories;

public sealed record RemoveReference(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, HostReference Reference)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);