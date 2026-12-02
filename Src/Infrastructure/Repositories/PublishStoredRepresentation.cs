namespace FileManager.Infrastructure.Repositories;

public sealed record PublishStoredRepresentation(Guid FileId, Guid OperationId, long ExpectedRevision,
    DateTimeOffset At, RepresentationSlot Slot, Guid SourceBlobId, BlobVersion Blob, bool PreserveBytes,
    Guid? WorkId = null, Guid? LeaseId = null, DateTimeOffset? RetireAfter = null)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);