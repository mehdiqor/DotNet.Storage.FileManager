namespace FileManager.Persistence;

/// <summary>
/// One atomic intent. Use a new operation ID for a changed intent and replay the identical intent
/// after an ambiguous commit. Revision zero is reserved for a new upload.
/// </summary>
public abstract record MetadataCommand(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At)
{
    /// <summary>Optional committed event. Capture depends on store configuration.</summary>
    public MetadataEvent? Event { get; init; }
}

public sealed record ClaimUpload(Guid FileId, Guid OperationId, DateTimeOffset At, UploadSession Session)
    : MetadataCommand(FileId, OperationId, 0, At)
{
    public UploadBatch? Batch { get; init; }
}

public sealed record AttachVerifiedBlob(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, BlobVersion Blob)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record AddReference(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, HostReference Reference)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record RemoveReference(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, HostReference Reference)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record SwitchRepresentation(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, BlobVersion Blob)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record ScheduleWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, MetadataWorkKind Kind, DateTimeOffset NotBefore)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record ClaimWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, Guid LeaseId, DateTimeOffset LeaseUntil)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record ReleaseWork(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid WorkId, Guid LeaseId, bool Completed)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record BeginUploadBatch(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, UploadBatch Batch)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record PublishUploadTarget(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BatchId, Guid TargetId, BlobVersion Blob, string? ObjectVersion)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record EditFileMetadata(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, string Name, string? Title)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record RequestDeletion(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid WorkId, DateTimeOffset NotBefore)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record TransferOwnership(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, string DestinationScope)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record RenewScanLease(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid BlobId, Guid LeaseId,
    DateTimeOffset Until) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record RecordScan(
    Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At, Guid BlobId, Guid LeaseId,
    BlobScan Scan, DateTimeOffset RetryAt) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record RejectUploadTarget(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BatchId, Guid TargetId, string ObjectVersion) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

/// <summary>Records a positive verdict independently verified against the exact physical bytes.</summary>
public sealed record QuarantineVerifiedBlob(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BlobId, string Sha256, BlobScan Scan) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record PublishStoredRepresentation(Guid FileId, Guid OperationId, long ExpectedRevision,
    DateTimeOffset At, RepresentationSlot Slot, Guid SourceBlobId, BlobVersion Blob, bool PreserveBytes,
    Guid? WorkId = null, Guid? LeaseId = null, DateTimeOffset? RetireAfter = null)
    : MetadataCommand(FileId, OperationId, ExpectedRevision, At);

public sealed record FinishRetirement(Guid FileId, Guid OperationId, long ExpectedRevision,
    DateTimeOffset At, Guid WorkId, Guid LeaseId) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);