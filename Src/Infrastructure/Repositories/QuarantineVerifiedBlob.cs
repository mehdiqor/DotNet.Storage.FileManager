namespace FileManager.Infrastructure.Repositories;

/// <summary>Records a positive verdict independently verified against the exact physical bytes.</summary>
public sealed record QuarantineVerifiedBlob(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At,
    Guid BlobId, string Sha256, BlobScan Scan) : MetadataCommand(FileId, OperationId, ExpectedRevision, At);