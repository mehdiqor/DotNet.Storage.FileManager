using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Scanning;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Files;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Application.Services.Operations;

internal sealed class RepresentationOptimizer(IMetadataStore metadata, FileAccess access, StorageLocations locations,
    VerifiedObjectTransfer transfer, UploadSpool spool, ScanCoordinator scanner, ScanState scans,
    FileLifecycleOptions lifecycle, TimeProvider clock, IServiceProvider services,
    MediaOptimizationOptions? options = null, OptimizationGate? gate = null) : IRepresentationOptimizer
{
    public async Task<OptimizationPage> RunPageAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var page = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var results = new List<OptimizationItem>();
        foreach (var file in page)
        {
            if (file.Upload.IsContentAnchor || file.State != FileLifecycle.Available ||
                !await access.AllowsAsync(actor, FilePermission.Maintain, file.Upload.OwnerScope, file.Id,
                    file.Upload.Purpose, cancellationToken))
                continue;
            try
            {
                results.Add(new(file.Id, await RunAsync(actor, file.Id, cancellationToken)));
            }
            catch (FileOperationException exception) when (exception.Code == FileError.NotFound)
            {
            }
        }

        return new(results, page.Count == limit ? page[^1].Id : null);
    }

    public async Task<OptimizationOutcome> RunAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Maintain, cancellationToken);
        return await RunForFileAsync(file, RepresentationSlot.Main, cancellationToken);
    }

    internal async Task<OptimizationOutcome> RunForFileAsync(FileSnapshot file, RepresentationSlot slot, CancellationToken cancellationToken)
    {
        if (options is null || gate is null)
            return OptimizationOutcome.Unsupported;

        if (!InWindow(options, clock.GetUtcNow()) || file.State != FileLifecycle.Available || file.Upload.IsContentAnchor ||
            !options.Purposes.Contains(file.Upload.Purpose) ||
            file.GetRepresentation(slot) is not { Optimized: false } blob ||
            blob.Length > options.MaximumInputBytes || locations.Find(blob.Store) is not { } source)
            return OptimizationOutcome.Skipped;

        var optimizer = services.GetKeyedService<IMediaOptimizer>(blob.ContentType) ??
            services.GetKeyedService<IMediaOptimizer>("*");
        if (optimizer is null)
            return OptimizationOutcome.Unsupported;

        var scan = await scans.ResolveAsync(blob, cancellationToken);
        if (scan is not null && scan.Verdict is not ScanVerdict.Disabled and not ScanVerdict.Clean)
            return OptimizationOutcome.Skipped;

        if (!await gate.Slots.WaitAsync(0, cancellationToken))
            return OptimizationOutcome.Busy;

        try
        {
            return await OptimizeAsync(file, slot, blob, source, optimizer, options, cancellationToken);
        }
        finally
        {
            gate.Slots.Release();
        }
    }

    private async Task<OptimizationOutcome> OptimizeAsync(FileSnapshot file, RepresentationSlot slot, BlobVersion blob,
        Application.Interfaces.IObjectStorage source, IMediaOptimizer processor, MediaOptimizationOptions limits, CancellationToken ct)
    {
        using var activity = OperationMetrics.Traces.StartActivity("file.optimize");
        var now = clock.GetUtcNow();
        var workId = VerifiedObjectTransfer.StableId($"optimize/{file.Id:N}/{blob.Id:N}");
        if (file.Work.All(work => work.Id != workId))
        {
            var scheduled = await metadata.ApplyAsync(new ScheduleWork(file.Id, Guid.NewGuid(), file.Revision, now,
                workId, MetadataWorkKind.Optimize, now), ct);
            if (scheduled.Outcome != MetadataOutcome.Applied)
                return OptimizationOutcome.Busy;

            file = await metadata.FindAsync(file.Id, ct) ?? throw new FileOperationException(FileError.NotFound);
        }

        var lease = Guid.NewGuid();
        var timeout = limits.JobTimeout ?? TimeSpan.FromMinutes(3);
        var claim = await metadata.ApplyAsync(new ClaimWork(file.Id, Guid.NewGuid(), file.Revision, now,
            workId, lease, now.Add(timeout).AddSeconds(30)), ct);
        if (claim.Outcome != MetadataOutcome.Applied)
            return OptimizationOutcome.Busy;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);

        try
        {
            await using var original = await transfer.ReadAsync(source, blob, limits.MaximumInputBytes, deadline.Token);
            var conversion = limits.Conversions?.SingleOrDefault(rule =>
                rule.Purpose == file.Upload.Purpose && rule.SourceMediaType == blob.ContentType);
            var result = await processor.ProcessAsync(new(original.Stream, blob.ContentType, blob.Length,
                conversion?.TargetMediaType), deadline.Token);
            if (result is null)
                return OptimizationOutcome.Skipped;

            await using var candidate = result.Content;
            if (result.MediaType != blob.ContentType && result.MediaType != conversion?.TargetMediaType)
                return OptimizationOutcome.Skipped;

            await using var content = await spool.VerifyAsync(candidate, new(result.MediaType),
                new UploadPurpose(blob.Length, new HashSet<string> { result.MediaType }), deadline.Token);
            if (content.Length >= blob.Length || 1 - (double)content.Length / blob.Length < limits.MinimumSavings)
                return OptimizationOutcome.Skipped;

            content.Stream.Position = 0;
            var verdict = await scanner.ScanAsync(content.Stream, "representation", deadline.Token);
            if (verdict is { Verdict: not ScanVerdict.Clean })
                return OptimizationOutcome.Skipped;

            var target = locations.Primary;
            var id = VerifiedObjectTransfer.StableId($"optimized/{workId:N}/{lease:N}/{content.Digest}/{target.Identity}");
            var key = $"objects/{file.Id:N}/optimized/{workId:N}/{lease:N}/{now.UtcTicks}/{id:N}";
            var saved = await transfer.WriteAsync(target, key, result.MediaType, content, deadline.Token);

            now = clock.GetUtcNow();
            var latest = await metadata.FindAsync(file.Id, deadline.Token);
            if (latest is null || latest.GetRepresentation(slot)?.Id != blob.Id || latest.Upload.OwnerScope != file.Upload.OwnerScope)
                return OptimizationOutcome.Busy;

            var updated = new BlobVersion(id, target.Identity, key, content.Digest, content.Length,
                result.MediaType, now, ETag: saved.ETag, VersionId: saved.VersionId, Scan: verdict, Optimized: true,
                Name: blob.Name, Title: blob.Title);
            var outcome = await metadata.ApplyAsync(new PublishStoredRepresentation(file.Id, id, latest.Revision, now,
                slot, blob.Id, updated, false, workId, lease, now.Add(lifecycle.CleanupGracePeriod)),
                deadline.Token);
            if (outcome.Outcome != MetadataOutcome.Applied)
                return OptimizationOutcome.Busy;

            OperationMetrics.Savings.Add(blob.Length - content.Length);
            return OptimizationOutcome.Optimized;
        }
        catch (FileOperationException exception) when (exception.Code == FileError.TooLarge)
        {
            return OptimizationOutcome.Skipped;
        }
        catch (Exception exception) when (!ct.IsCancellationRequested &&
            exception is IOException or FileOperationException or OperationCanceledException)
        {
            OperationMetrics.Retries.Add(1);
            return OptimizationOutcome.Failed;
        }
        finally
        {
            if (!ct.IsCancellationRequested && await metadata.FindAsync(file.Id, ct) is { } latest &&
                latest.Work.Any(work => work.Id == workId && work.LeaseId == lease))
                await metadata.ApplyAsync(new ReleaseWork(file.Id, Guid.NewGuid(), latest.Revision, clock.GetUtcNow(),
                    workId, lease, true), ct);
        }
    }

    private static bool InWindow(MediaOptimizationOptions options, DateTimeOffset now)
    {
        if (options.Start is not { } start || options.End is not { } end)
            return true;
        var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, options.TimeZone ?? TimeZoneInfo.Utc).DateTime);
        return start < end ? local >= start && local < end : local >= start || local < end;
    }
}