namespace FileManager.Infrastructure.Repositories;

public sealed record SwitchRepresentation(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, BlobVersion Blob)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);