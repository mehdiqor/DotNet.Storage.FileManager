namespace FileManager.Infrastructure.Repositories;

/// <summary>Stops publication of the unfinished targets in a direct session.</summary>
public sealed record CancelUploadBatch(Guid FileId, Guid OperationId, long ExpectedRevision,
    DateTimeOffset At, Guid BatchId) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);