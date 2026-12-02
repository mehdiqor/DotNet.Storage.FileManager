namespace FileManager.Infrastructure.Repositories;

public sealed record EditFileMetadata(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, string Name, string? Title)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);