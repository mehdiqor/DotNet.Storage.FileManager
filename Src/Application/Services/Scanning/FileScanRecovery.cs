using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces.Scanning;
using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Scanning;

internal sealed class FileScanRecovery(IMetadataStore metadata, StorageLocations locations,
    ScanCoordinator scanner, FileScanningOptions options, TimeProvider clock) : IFileScanRecovery
{
    public async Task<ScanRecoveryReport> RunAsync(Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var page = await metadata.ListAsync(after, limit, cancellationToken);
        var claimed = 0;
        var resolved = 0;
        var pending = 0;
        TimeSpan? oldest = null;
        foreach (var file in page)
        {
            if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
                continue;

            foreach (var work in file.Work.Where(value => value.Kind == MetadataWorkKind.Scan))
            {
                var blob = file.Versions.FirstOrDefault(value => value.Id == work.Id);
                if (blob?.Scan is null)
                    continue;

                var now = clock.GetUtcNow();
                var age = now - blob.VerifiedAt;
                OperationMetrics.WorkLag.Record(age.TotalSeconds);
                if (oldest is null || oldest < age)
                    oldest = age;

                pending++;
                if (work.NotBefore > now || work.LeaseUntil > now)
                    continue;

                var outcome = await ProcessAsync(file.Id, blob, work.Attempts, cancellationToken);
                if (outcome.Claimed)
                    claimed++;
                if (outcome.Resolved)
                {
                    pending--;
                    resolved++;
                }
            }
        }

        return new(page.Count == limit ? page[^1].Id : null, claimed, resolved, pending, oldest);
    }

    private async Task<(bool Claimed, bool Resolved)> ProcessAsync(Guid fileId, BlobVersion blob, int attempts, CancellationToken ct)
    {
        var lease = Guid.NewGuid();
        var claimed = await ApplyAsync(fileId, (file, now) => new ClaimWork(fileId, Guid.NewGuid(),
            file.Revision, now, blob.Id, lease, now.Add(options.LeaseDuration)), ct);
        if (!claimed)
            return (false, false);

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var scan = ScanBlobAsync(blob, lifetime.Token);
        try
        {
            var pulse = options.LeaseDuration / 3;
            while (!scan.IsCompleted)
            {
                using var delay = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (await Task.WhenAny(scan, Task.Delay(pulse, clock, delay.Token)) == scan)
                {
                    await delay.CancelAsync();
                    break;
                }

                ct.ThrowIfCancellationRequested();
                if (!await ApplyAsync(fileId, (file, now) => new RenewScanLease(fileId, Guid.NewGuid(),
                    file.Revision, now, blob.Id, lease, now.Add(options.LeaseDuration)), ct))
                    return (true, false);
            }

            var verdict = await scan;
            if (verdict.Verdict == ScanVerdict.Unscanned)
                OperationMetrics.Retries.Add(1);
            var backoff = TimeSpan.FromSeconds(Math.Min(3600, 5 * Math.Pow(2, Math.Min(attempts, 12))));
            var updated = await ApplyAsync(fileId, (file, now) => new RecordScan(fileId, Guid.NewGuid(),
                file.Revision, now, blob.Id, lease, verdict, now.Add(backoff)), ct);
            return (true, updated && verdict.Verdict is ScanVerdict.Clean or ScanVerdict.Infected);
        }
        finally
        {
            if (!scan.IsCompleted)
            {
                await lifetime.CancelAsync();
                try
                {
                    await scan;
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                }
            }
        }
    }

    private async Task<BlobScan> ScanBlobAsync(BlobVersion blob, CancellationToken ct)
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

    private async Task<bool> ApplyAsync(Guid fileId, Func<FileSnapshot, DateTimeOffset, MetadataCommand> command,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var file = await metadata.FindAsync(fileId, ct);
            if (file is null)
                return false;

            var result = await metadata.ApplyAsync(command(file, clock.GetUtcNow()), ct);
            if (result.Outcome != MetadataOutcome.Conflict)
                return result.Outcome == MetadataOutcome.Applied;
        }

        return false;
    }
}