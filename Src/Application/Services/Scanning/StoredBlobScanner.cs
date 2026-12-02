using FileManager.Application.Contracts;
using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Scanning;

internal sealed class StoredBlobScanner(StorageLocations locations, ScanCoordinator scanner, TimeProvider clock)
{
    internal async Task<BlobScan> ScanAsync(BlobVersion blob, CancellationToken ct)
    {
        var prior = blob.Scan ?? throw new InvalidOperationException("The selected scan job has no policy.");
        if (prior.Policy != scanner.Policy)
            return prior with { Verdict = ScanVerdict.Unscanned, Reason = ScanReason.PolicyUnavailable, CheckedAt = clock.GetUtcNow() };

        var storage = locations.Find(blob.Store);
        if (storage is null)
            return prior with { Verdict = ScanVerdict.Unscanned, Reason = ScanReason.ObjectUnavailable, CheckedAt = clock.GetUtcNow() };

        var stored = await storage.StatAsync(blob.Key, ct, blob.VersionId);
        if (stored is null || stored.Length != blob.Length || (blob.ETag is { } etag && etag != stored.ETag))
            return prior with { Verdict = ScanVerdict.Unscanned, Reason = ScanReason.ObjectUnavailable, CheckedAt = clock.GetUtcNow() };

        await using var opened = await storage.OpenAsync(blob.Key, expected: stored, cancellationToken: ct);
        using var input = new ScanInput(opened.Content);
        var checkedBytes = await scanner.ScanAsync(input, "representation", ct);
        if (checkedBytes is null)
            return prior with { Verdict = ScanVerdict.Unscanned, Reason = ScanReason.PolicyUnavailable, CheckedAt = clock.GetUtcNow() };
        if (checkedBytes.Verdict is ScanVerdict.Clean or ScanVerdict.Infected && !input.Matches(blob.Length, blob.Sha256))
            return prior with { Verdict = ScanVerdict.Unscanned, Reason = ScanReason.ObjectUnavailable, CheckedAt = clock.GetUtcNow() };

        return checkedBytes;
    }
}