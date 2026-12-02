namespace FileManager.Infrastructure.Repositories;

public sealed record TransferOwnership(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, string DestinationScope)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);