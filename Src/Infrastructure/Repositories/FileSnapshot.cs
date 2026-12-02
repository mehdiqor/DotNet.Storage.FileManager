using System.Collections.Immutable;

namespace FileManager.Infrastructure.Repositories;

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