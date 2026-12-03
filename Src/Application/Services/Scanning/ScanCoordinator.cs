using System.Net.Sockets;
using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;

namespace FilePorter.Application.Services.Scanning;

internal sealed class ScanCoordinator(
    TimeProvider clock,
    FileScanningOptions? options = null,
    IVirusScanningService? scanner = null)
{
    internal async Task<BlobScan?> ScanAsync(Stream content, string name, CancellationToken ct)
    {
        if (options is null)
            return null;

        var result = new ScanResult(ScanVerdict.Unscanned, ScanReason.ScannerUnavailable);
        if (scanner is not null)
        {
            try
            {
                result = await scanner.ScanAsync(content, name, ct);
            }
            catch (Exception exception) when (
                !ct.IsCancellationRequested &&
                exception is IOException or HttpRequestException or SocketException or TimeoutException or OperationCanceledException)
            {
                // Transport failures leave a durable job.
            }
        }

        ct.ThrowIfCancellationRequested();

        return result.Verdict is ScanVerdict.Clean or ScanVerdict.Infected
            ? new BlobScan(options.Policy, result.Verdict, null, clock.GetUtcNow())
            : new BlobScan(
                options.Policy,
                ScanVerdict.Unscanned,
                result.Reason ?? ScanReason.ScannerUnavailable,
                clock.GetUtcNow());
    }
}