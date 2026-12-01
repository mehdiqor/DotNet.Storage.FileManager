using FileManager.Application.DTOs;
using FileManager.Domain.Exceptions;
using FileManager.Files;
using FileManager.Persistence;
using FileManager.Scanning;
using FileManager.Uploads;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FileManager.Operations;

public sealed record MediaOptimizationInput(Stream Content, string MediaType, long Length);

/// <summary>Returns a caller-owned candidate only after establishing format-specific equivalence.</summary>
public interface IMediaOptimizer
{
    Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken);
}

public sealed record MediaOptimizationOptions(IReadOnlySet<string> Purposes, long MaximumInputBytes = 128L * 1024 * 1024,
    double MinimumSavings = 0.1, int ConcurrentJobs = 2, TimeSpan? JobTimeout = null,
    TimeZoneInfo? TimeZone = null, TimeOnly? Start = null, TimeOnly? End = null);

public enum OptimizationOutcome { Optimized, Skipped, Busy, Unsupported, Failed }

public sealed record OptimizationItem(Guid FileId, OptimizationOutcome Outcome);
public sealed record OptimizationPage(IReadOnlyList<OptimizationItem> Files, Guid? Cursor);

public interface IRepresentationOptimizer
{
    Task<OptimizationPage> RunPageAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default);
    Task<OptimizationOutcome> RunAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
}

public static class MediaOptimizationRegistration
{
    public static FileManagerBuilder UseMediaOptimizer<T>(this FileManagerBuilder builder, MediaOptimizationOptions options)
        where T : class, IMediaOptimizer
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaximumInputBytes <= 0 || !double.IsFinite(options.MinimumSavings) ||
            options.MinimumSavings is <= 0 or >= 1 || options.ConcurrentJobs <= 0 ||
            options.JobTimeout is { } timeout && (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromDays(1)) ||
            (options.Start is null) != (options.End is null) || (options.Start is not null && options.Start == options.End))
            throw new ArgumentException("Configure valid optimization resource limits and a complete scheduling window.", nameof(options));

        builder.Services.TryAddScoped<T>();
        builder.Services.AddScoped<IMediaOptimizer>(services => services.GetRequiredService<T>());
        builder.Services.AddSingleton(options with { Purposes = options.Purposes.ToHashSet(StringComparer.Ordinal) });
        builder.Services.AddSingleton(new OptimizationGate(options.ConcurrentJobs));
        return builder;
    }
}

internal sealed class OptimizationGate(int concurrency) : IDisposable
{
    internal SemaphoreSlim Slots { get; } = new(concurrency);
    public void Dispose() => Slots.Dispose();
}

internal sealed class RepresentationOptimizer(IMetadataStore metadata, FileAccess access, StorageLocations locations,
    VerifiedObjectTransfer transfer, UploadSpool spool, ScanCoordinator scanner, ScanState scans,
    FileLifecycleOptions lifecycle, TimeProvider clock, IMediaOptimizer? optimizer = null,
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
        if (optimizer is null || options is null || gate is null)
            return OptimizationOutcome.Unsupported;

        if (!InWindow(options, clock.GetUtcNow()) || file.State != FileLifecycle.Available ||
            !options.Purposes.Contains(file.Upload.Purpose) ||
            file.GetRepresentation(RepresentationSlot.Main) is not { Optimized: false } blob ||
            blob.Length > options.MaximumInputBytes || locations.Find(blob.Store) is not { } source)
            return OptimizationOutcome.Skipped;

        var scan = await scans.ResolveAsync(blob, cancellationToken);
        if (scan is not null && scan.Verdict is not ScanVerdict.Disabled and not ScanVerdict.Clean)
            return OptimizationOutcome.Skipped;

        if (!await gate.Slots.WaitAsync(0, cancellationToken))
            return OptimizationOutcome.Busy;

        try
        {
            return await OptimizeAsync(file, blob, source, optimizer, options, cancellationToken);
        }
        finally
        {
            gate.Slots.Release();
        }
    }

    private async Task<OptimizationOutcome> OptimizeAsync(FileSnapshot file, BlobVersion blob,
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
            await using var candidate = await processor.OptimizeAsync(new(original.Stream, blob.ContentType, blob.Length), deadline.Token);
            if (candidate is null)
                return OptimizationOutcome.Skipped;

            await using var content = await spool.VerifyAsync(candidate, new(blob.ContentType),
                new UploadPurpose(blob.Length, new HashSet<string> { blob.ContentType }), deadline.Token);
            if (content.Length >= blob.Length || 1 - (double)content.Length / blob.Length < limits.MinimumSavings)
                return OptimizationOutcome.Skipped;

            var target = locations.Primary;
            var id = VerifiedObjectTransfer.StableId($"optimized/{workId:N}/{content.Digest}/{target.Identity}");
            var key = $"objects/{file.Id:N}/optimized/{id:N}";
            var saved = await transfer.WriteAsync(target, key, blob.ContentType, content, deadline.Token);
            content.Stream.Position = 0;
            var verdict = await scanner.ScanAsync(content.Stream, "representation", deadline.Token);
            if (verdict is { Verdict: not ScanVerdict.Clean })
                return OptimizationOutcome.Skipped;

            now = clock.GetUtcNow();
            var latest = await metadata.FindAsync(file.Id, deadline.Token);
            if (latest?.ActiveBlobId != blob.Id || latest.Upload.OwnerScope != file.Upload.OwnerScope)
                return OptimizationOutcome.Busy;

            var updated = new BlobVersion(id, target.Identity, key, content.Digest, content.Length,
                blob.ContentType, now, ETag: saved.ETag, VersionId: saved.VersionId, Scan: verdict, Optimized: true);
            var outcome = await metadata.ApplyAsync(new PublishStoredRepresentation(file.Id, id, latest.Revision, now,
                RepresentationSlot.Main, blob.Id, updated, false, workId, lease, now.Add(lifecycle.CleanupGracePeriod)),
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