using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Application.Services.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class OptimizationCandidate(
    VerifiedObjectTransfer transfer,
    UploadSpool spool,
    ScanCoordinator scanner,
    StorageLocations locations)
{
    internal async Task<BlobVersion?> CreateAsync(FileSnapshot file, BlobVersion originalBlob,
        IObjectStorage source, IMediaOptimizer optimizer, OptimizationLease lease,
        MediaOptimizationOptions options, CancellationToken cancellationToken)
    {
        await using var original = await transfer.ReadAsync(source, originalBlob, options.MaximumInputBytes,
            cancellationToken);
        var conversion = options.Conversions?.SingleOrDefault(rule =>
            rule.Purpose == file.Upload.Purpose && rule.SourceMediaType == originalBlob.ContentType);

        var input = new MediaOptimizationInput(original.Stream, originalBlob.ContentType, originalBlob.Length,
            conversion?.TargetMediaType);
        var result = await optimizer.ProcessAsync(input, cancellationToken);
        if (result is null)
            return null;

        await using var candidate = result.Content;
        if (result.MediaType != originalBlob.ContentType && result.MediaType != conversion?.TargetMediaType)
            return null;

        var purpose = new UploadPurpose(originalBlob.Length, new HashSet<string> { result.MediaType });
        await using var verified = await spool.VerifyAsync(candidate, new UploadContent(result.MediaType), purpose, cancellationToken);
        var savings = 1 - (double)verified.Length / originalBlob.Length;
        if (verified.Length >= originalBlob.Length || savings < options.MinimumSavings)
            return null;

        verified.Stream.Position = 0;
        var verdict = await scanner.ScanAsync(verified.Stream, "representation", cancellationToken);
        if (verdict is { Verdict: not ScanVerdict.Clean })
            return null;

        var target = locations.Primary;
        var id = VerifiedObjectTransfer.StableId(
            $"optimized/{lease.WorkId:N}/{lease.Token:N}/{verified.Digest}/{target.Identity}");
        var objectKey = new OptimizationObjectKey(lease.WorkId, lease.Token, lease.ClaimedAt.UtcTicks);
        var key = objectKey.Format(file.Id, id);
        var stored = await transfer.WriteAsync(target, key, result.MediaType, verified, cancellationToken);

        return new BlobVersion(id, target.Identity, key, verified.Digest, verified.Length, result.MediaType,
            lease.ClaimedAt, ETag: stored.ETag, VersionId: stored.VersionId, Scan: verdict, Optimized: true,
            Name: originalBlob.Name, Title: originalBlob.Title);
    }
}