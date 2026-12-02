using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class RepresentationOptimizationRunner(
    StorageLocations locations,
    ScanState scans,
    OptimizationWork work,
    OptimizationCandidate candidate,
    Func<string, IMediaOptimizer?> findOptimizer,
    MediaOptimizationPolicy? policy = null)
{
    internal async Task<OptimizationOutcome> RunAsync(
        FileSnapshot file,
        RepresentationSlot slot,
        CancellationToken cancellationToken)
    {
        if (policy is null)
            return OptimizationOutcome.Unsupported;

        if (!policy.Allows(file) || file.GetRepresentation(slot) is not { Optimized: false } blob)
            return OptimizationOutcome.Skipped;

        var options = policy.Options;
        var source = locations.Find(blob.Store);
        if (source is null || blob.Length > options.MaximumInputBytes)
            return OptimizationOutcome.Skipped;

        var optimizer = findOptimizer(blob.ContentType);
        if (optimizer is null)
            return OptimizationOutcome.Unsupported;

        var scan = await scans.ResolveAsync(blob, cancellationToken);
        if (scan is not null && scan.Verdict is not ScanVerdict.Disabled and not ScanVerdict.Clean)
            return OptimizationOutcome.Skipped;

        if (!await policy.Slots.WaitAsync(0, cancellationToken))
            return OptimizationOutcome.Busy;

        try
        {
            using var activity = OperationMetrics.Traces.StartActivity("file.optimize");
            activity?.SetTag("file.id", file.Id);
            activity?.SetTag("file.representation", slot.ToString());

            var timeout = options.JobTimeout ?? TimeSpan.FromMinutes(3);
            var lease = await work.ClaimAsync(file, blob.Id, timeout, cancellationToken);
            if (lease is null)
                return OptimizationOutcome.Busy;

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);

            try
            {
                var optimized = await candidate.CreateAsync(file, blob, source, optimizer, lease, options, deadline.Token);
                if (optimized is null)
                    return OptimizationOutcome.Skipped;

                if (!await work.PublishAsync(file, slot, blob.Id, optimized, lease, deadline.Token))
                    return OptimizationOutcome.Busy;

                OperationMetrics.Savings.Add(blob.Length - optimized.Length);
                return OptimizationOutcome.Optimized;
            }
            catch (FileOperationException exception) when (exception.Code == FileError.TooLarge)
            {
                return OptimizationOutcome.Skipped;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                exception is IOException or FileOperationException or OperationCanceledException)
            {
                OperationMetrics.Retries.Add(1);
                return OptimizationOutcome.Failed;
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                    await work.ReleaseAsync(file.Id, lease, cancellationToken);
            }
        }
        finally
        {
            policy.Slots.Release();
        }
    }
}