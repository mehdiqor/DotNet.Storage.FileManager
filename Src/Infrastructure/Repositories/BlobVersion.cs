using System.Text.Json.Serialization;

namespace FileManager.Infrastructure.Repositories;

/// <summary>A verified, immutable representation of a file.</summary>
public sealed record BlobVersion(
    Guid Id, string Store, string Key, string Sha256, long Length, string ContentType, DateTimeOffset VerifiedAt,
    Guid? ContentAnchorId = null, string? ETag = null, string? VersionId = null, BlobScan? Scan = null, Guid? PreviousBlobId = null, bool Optimized = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null);