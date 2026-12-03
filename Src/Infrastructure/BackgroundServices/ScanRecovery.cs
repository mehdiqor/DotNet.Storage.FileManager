using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Contracts;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using FilePorter.Infrastructure.Repositories;
using FilePorter.Infrastructure.Services;

namespace FilePorter.Infrastructure.BackgroundServices;

internal sealed class ScanRecovery(
    GuardedMetadataStore metadata,
    GuardedObjectStorage storage,
    ScanCoordinator scanner,
    VerifiedObjectTransfer transfer,
    FileScanningOptions options,
    TimeProvider clock,
    FilePorterLog<ScanRecovery> log)
{
    internal async Task RunAsync(CancellationToken ct)
    {
        var due = await metadata.DueScansAsync(clock.GetUtcNow(), 32, ct);
        foreach (var file in due)
            await ScanAsync(file, ct);
    }

    private async Task ScanAsync(CatalogFile file, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var slot = file.Main?.ScanDue <= now ? RepresentationSlot.Main : RepresentationSlot.Thumbnail;
        var representation = file.GetSlot(slot);
        if (representation is null || representation.ScanDue > now || representation.ScanDue is null)
            return;

        log.Start("Claim recovery scan", file.Id);
        var token = Guid.NewGuid();
        var claimed = representation with
        {
            ScanLease = token, ScanDue = now + options.LeaseDuration, ScanAttempts = Math.Min(30, representation.ScanAttempts + 1)
        };
        if (!await metadata.CommitAsync(file, file.SetSlot(slot, claimed), null, null, ct))
            return;

        log.Done("Claim recovery scan", file.Id);
        var result = await ReadAndScanAsync(file, claimed, ct);
        if (result is null)
            return;

        log.Start("Apply recovery scan", file.Id);
        for (var retry = 0; retry < 5; retry++)
        {
            var current = await metadata.FindFileAsync(file.Id, ct);
            if (current is not { State: FileLifecycle.Available } ||
                current.GetSlot(slot) is not { } latest || latest.ScanLease != token ||
                latest.Id != representation.Id || latest.Sha256 != representation.Sha256 ||
                latest.ScanDue <= clock.GetUtcNow())
                return;

            var next = latest with
            {
                Scan = result,
                ScanLease = null,
                ScanDue = result.Verdict == ScanVerdict.Unscanned
                    ? clock.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(3600, 5 * Math.Pow(2, latest.ScanAttempts)))
                    : null
            };
            if (await metadata.CommitAsync(current, current.SetSlot(slot, next), null, null, ct))
            {
                log.Done("Apply recovery scan", file.Id);
                return;
            }
        }
    }

    private async Task<BlobScan?> ReadAndScanAsync(
        CatalogFile file,
        Representation representation,
        CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.LeaseDuration);
        try
        {
            if (storage.Identity != representation.Store)
                return Unavailable();

            await using var exact = await transfer.ReadAsync(
                storage,
                representation,
                representation.Object.Length,
                limit.Token);
            return await scanner.ScanAsync(exact.Stream, representation.Name ?? file.Name, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (exception is FileOperationException or IOException or HttpRequestException or
            FilePorterProviderException
            {
                Code: FileError.StorageProviderFailure,
                InnerException: IOException or HttpRequestException
            })
        {
            return Unavailable();
        }
    }

    private BlobScan Unavailable() =>
        new(options.Policy, ScanVerdict.Unscanned, ScanReason.ObjectUnavailable, clock.GetUtcNow());
}