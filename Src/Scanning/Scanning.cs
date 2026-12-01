using FileManager.Application.DTOs;
using FileManager.Application.Interfaces;
using FileManager.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FileManager.Scanning;

public sealed record FileScanningOptions(string Policy, TimeSpan? PollInterval = null, TimeSpan? Lease = null)
{
    internal TimeSpan Interval => PollInterval ?? TimeSpan.FromSeconds(10);
    internal TimeSpan LeaseDuration => Lease ?? TimeSpan.FromMinutes(2);
}

public sealed record ScanRecoveryReport(Guid? Cursor, int Claimed, int Resolved, int Pending, TimeSpan? OldestAge);

public interface IFileScanRecovery
{
    Task<ScanRecoveryReport> RunAsync(Guid? after = null, int limit = 100, CancellationToken cancellationToken = default);
}

public static class FileScanningRegistration
{
    /// <summary>Enables initial scanning and automatic rescan when the host starts its hosted services.</summary>
    public static FileManagerBuilder EnableScanning(this FileManagerBuilder builder, FileScanningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Policy);
        if (options.Interval <= TimeSpan.Zero || options.LeaseDuration < TimeSpan.FromSeconds(3))
            throw new ArgumentException("Set a positive poll interval and a scan lease of at least three seconds.", nameof(options));

        builder.Services.AddSingleton(options);
        builder.Services.TryAddScoped<IFileScanRecovery, FileScanRecovery>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ScanRecoveryWorker>());
        return builder;
    }
}

internal sealed class ScanCoordinator(TimeProvider clock, FileScanningOptions? options = null,
    IVirusScanningService? scanner = null)
{
    internal string? Policy => options?.Policy;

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
            catch (Exception exception) when (!ct.IsCancellationRequested &&
                exception is IOException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException)
            {
                // Transport failures leave a durable job.
            }
        }

        ct.ThrowIfCancellationRequested();
        return result.Verdict is ScanVerdict.Clean or ScanVerdict.Infected
            ? new(options.Policy, result.Verdict, null, clock.GetUtcNow())
            : new(options.Policy, ScanVerdict.Unscanned, result.Reason ?? ScanReason.ScannerUnavailable, clock.GetUtcNow());
    }
}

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
            return new("unavailable", ScanVerdict.Pending, ScanReason.ObjectUnavailable, blob.VerifiedAt);

        return physical.Scan;
    }
}