using FileManager.Application.Contracts;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Scanning;

internal sealed class ScanState(IMetadataStore metadata)
{
    internal async Task<BlobScan?> ResolveAsync(BlobVersion blob, CancellationToken ct)
    {
        if (blob.ContentAnchorId is not { } anchor)
            return blob.Scan;

        var actual = await metadata.FindAsync(anchor, ct);
        if (actual is not { State: FileLifecycle.Available } ||
            actual.Versions.FirstOrDefault(value => value.Id == actual.ActiveBlobId &&
                value.Key == blob.Key && value.Store == blob.Store && value.Sha256 == blob.Sha256) is not { } physical)
            return new BlobScan("unavailable", ScanVerdict.Pending, ScanReason.ObjectUnavailable, blob.VerifiedAt);

        return physical.Scan;
    }
}