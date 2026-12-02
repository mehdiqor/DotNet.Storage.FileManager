namespace FileManager.Application.Contracts.Uploads;

public sealed record FileMetadataEdit(
    Guid OperationId,
    long ExpectedRevision,
    DateTimeOffset OccurredAt,
    string Name,
    string? Title = null);