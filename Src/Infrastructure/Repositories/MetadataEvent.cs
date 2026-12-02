using FileManager.Application.Contracts;

namespace FileManager.Infrastructure.Repositories;

/// <summary>A transport-neutral event captured with its originating metadata change.</summary>
public sealed record MetadataEvent(
    Guid Id, string Kind, int SchemaVersion, Guid FileId, Guid? BlobId,
    DateTimeOffset OccurredAt, string? CorrelationId = null, long Sequence = 0, string? Scope = null, bool? Available = null, ScanVerdict? ScanVerdict = null, ScanReason? ScanReason = null, Guid? ContentId = null);