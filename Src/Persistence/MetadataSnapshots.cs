using System.Collections.Immutable;
using FileManager.Application.DTOs;

namespace FileManager.Persistence;

/// <summary>Lifecycle state of the logical file. Cleanup prevents new references once it is claimed.</summary>
public enum FileLifecycle { Pending, Available, Deleting, Deleted }

/// <summary>Processing or recovery work coordinated through expiring leases.</summary>
public enum MetadataWorkKind { Cleanup, Verify, Scan, Optimize, RetireRepresentation }

/// <summary>A durable claim for one scoped upload intent.</summary>
public sealed record UploadSession(
    string OwnerScope, string IdempotencyKey, string Purpose, string Name, DateTimeOffset ExpiresAt,
    string? Title = null, bool IsContentAnchor = false, string? OriginalOwnerScope = null);

/// <summary>A verified, immutable representation of a file.</summary>
public sealed record BlobVersion(
    Guid Id, string Store, string Key, string Sha256, long Length, string ContentType, DateTimeOffset VerifiedAt,
    Guid? ContentAnchorId = null, string? ETag = null, string? VersionId = null, BlobScan? Scan = null, Guid? PreviousBlobId = null, bool Optimized = false);

/// <summary>Scan outcome for exact immutable bytes and their policy.</summary>
public sealed record BlobScan(string Policy, ScanVerdict Verdict, ScanReason? Reason, DateTimeOffset CheckedAt);

/// <summary>An opaque host record and slot within the file's owner scope.</summary>
public sealed record HostReference(string Kind, string RecordId, string Slot);

/// <summary>A lease token fences completion by workers under a previous claim.</summary>
public sealed record MetadataWork(
    Guid Id, MetadataWorkKind Kind, DateTimeOffset NotBefore, Guid? LeaseId = null, DateTimeOffset? LeaseUntil = null, int Attempts = 0, Guid? TargetBlob = null);

/// <summary>A transport-neutral event captured with its originating metadata change.</summary>
public sealed record MetadataEvent(
    Guid Id, string Kind, int SchemaVersion, Guid FileId, Guid? BlobId,
    DateTimeOffset OccurredAt, string? CorrelationId = null, long Sequence = 0, string? Scope = null, bool? Available = null, ScanVerdict? ScanVerdict = null, ScanReason? ScanReason = null, Guid? ContentId = null);

/// <summary>A consistent snapshot at the specified revision. Children are immutable values.</summary>
public sealed record FileSnapshot(
    Guid Id,
    long Revision,
    DateTimeOffset CreatedAt,
    FileLifecycle State,
    UploadSession Upload,
    Guid? ActiveBlobId,
    ImmutableArray<BlobVersion> Versions,
    ImmutableArray<HostReference> References,
    ImmutableArray<MetadataWork> Work)
{
    public Guid? ThumbnailBlobId { get; init; }
    public ImmutableArray<UploadBatch> Uploads { get; init; } = [];
}

/// <summary>Independently verified upload targets.</summary>
public enum RepresentationSlot { Main, Thumbnail }

public sealed record UploadTargetState(
    Guid Id, RepresentationSlot Slot, string MediaType, long? DeclaredLength,
    string? DeclaredDigest, Guid? PublishedBlobId = null, string? ObjectVersion = null, string? RejectedVersion = null);

public sealed record UploadBatch(
    Guid Id, string Fingerprint, DateTimeOffset ExpiresAt, bool Direct,
    ImmutableArray<UploadTargetState> Targets, string? StagingStore = null);