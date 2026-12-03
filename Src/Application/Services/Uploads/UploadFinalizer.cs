using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Files;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces;
using FilePorter.Application.Services.Operations;
using FilePorter.Application.Services.Scanning;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;

namespace FilePorter.Application.Services.Uploads;

internal sealed class UploadFinalizer(
    IMetadataStore metadata,
    IObjectStorage storage,
    UploadValidation validation,
    UploadSpool spool,
    InlineOptimization optimizer,
    ScanCoordinator scanner,
    VerifiedObjectTransfer transfer,
    FileLifecycleOptions lifecycle,
    TimeProvider clock)
{
    internal async Task<UploadCompletionRes> PublishAsync(
        CatalogFile file,
        UploadSession session,
        Guid targetId,
        VerifiedUpload? streamed,
        string? expectedVersion,
        CancellationToken ct)
    {
        var target = session.GetTarget(targetId);
        if (storage.Identity != session.Store)
            throw new FileOperationException(FileError.Unavailable);

        if (session.ExpiresAt <= clock.GetUtcNow())
            throw new FileOperationException(FileError.Expired);

        if (target.Published is { } published)
            return await ReplayAsync(session, target, published, expectedVersion, ct);

        var now = clock.GetUtcNow();
        session.DemandActive(file, now);

        var attempt = Guid.NewGuid();
        var claimed = target.Claim(attempt, now, lifecycle.CleanupLease);
        if (!await metadata.CommitAsync(null, null, session, session.SetTarget(claimed), ct))
            return await FindResultAsync(session.Id, targetId, expectedVersion, ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(lifecycle.CleanupLease);
        try
        {
            return await FinalizeAsync(file, session, claimed, attempt, streamed, expectedVersion, deadline.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var recovered = await RecoverClaimAsync(session.Id, targetId, attempt, expectedVersion);
            if (recovered is not null && !ct.IsCancellationRequested)
                return recovered;

            throw;
        }
    }

    private async Task<UploadCompletionRes> FinalizeAsync(
        CatalogFile file,
        UploadSession session,
        UploadTarget target,
        Guid attempt,
        VerifiedUpload? streamed,
        string? expectedVersion,
        CancellationToken ct)
    {
        var type = target.Content.MediaType;
        var staging = SessionCatalog.StagingKey(session.Id, target.Id);
        var staged = streamed is null
            ? await storage.StatAsync(
                staging,
                ct,
                expectedVersion) ?? throw new FileOperationException(FileError.Unavailable)
            : null;
        if (staged is not null && staged.VersionId is null && staged.ETag is null)
            throw new FileOperationException(FileError.Unavailable);
        if (expectedVersion is not null && staged?.VersionId != expectedVersion)
            throw new FileOperationException(FileError.Conflict);

        await using var source = staged is null ? null : await storage.OpenAsync(
            staging,
            expected: staged,
            cancellationToken: ct);
        await using var verified = source is null ? null : await spool.VerifyAsync(
            source.Content,
            target.Content with { DeclaredLength = target.Content.DeclaredLength ?? staged?.Length },
            validation.GetPurpose(file.Purpose),
            ct);
        var original = streamed ?? verified ?? throw new FileOperationException(FileError.InvalidUpload);
        var candidate = await optimizer.TryAsync(original, file.Purpose, type, ct);
        await using var optimized = candidate?.Bytes;
        var bytes = optimized ?? original;
        type = candidate?.MediaType ?? type;

        bytes.Stream.Position = 0;
        var scan = await scanner.ScanAsync(bytes.Stream, target.Content.Name ?? file.Name, ct);
        if (scan?.Verdict == ScanVerdict.Infected)
            throw new FileOperationException(FileError.Unavailable);

        var key = SessionCatalog.FinalKey(file.Id, attempt);
        var saved = await transfer.WriteAsync(storage, key, type, bytes, ct);
        var representation = Representation.Create(
            attempt,
            storage.Identity,
            key,
            bytes.Digest,
            type,
            saved,
            PublishedName(target, file, type),
            target.Content.Title,
            scan,
            scan?.Verdict == ScanVerdict.Unscanned ? clock.GetUtcNow() : null);

        return await CommitAsync(file.Id, session.Id, target.Id, staged, representation, ct);
    }

    private async Task<UploadCompletionRes> CommitAsync(
        Guid fileId,
        Guid sessionId,
        Guid targetId,
        StoredObject? staged,
        Representation representation,
        CancellationToken ct)
    {
        var attempt = representation.Id;
        var sourceVersion = staged?.VersionId;
        for (var retry = 0; retry < 5; retry++)
        {
            var file = await metadata.FindFileAsync(fileId, ct) ?? throw new FileOperationException(FileError.NotFound);
            var session = await metadata.FindSessionAsync(sessionId, ct) ?? throw new FileOperationException(FileError.Expired);
            var target = session.GetTarget(targetId);
            if (target.Published is { } published)
                return await ReplayAsync(session, target, published, sourceVersion, ct);

            var now = clock.GetUtcNow();
            session.DemandActive(file, now);
            if (target.Attempts[^1] != attempt || target.LeaseUntil <= now)
                throw new FileOperationException(FileError.Conflict);

            var retired = file.GetSlot(target.Slot);
            var nextTarget = target with { Published = attempt, SourceObject = staged, LeaseUntil = null, Retired = retired };
            var nextSession = session.SetTarget(nextTarget);
            if (retired is not null && nextSession.CleanupAt < now + lifecycle.CleanupGracePeriod)
                nextSession = nextSession with { CleanupAt = now + lifecycle.CleanupGracePeriod };

            var nextFile = file.SetSlot(target.Slot, representation);
            if (nextSession.Complete)
                nextFile = nextFile with { ActiveSession = null };

            if (await metadata.CommitAsync(file, nextFile, session, nextSession, ct))
                return nextTarget.ToCompletion(file.Id, attempt);
        }

        return await FindResultAsync(sessionId, targetId, sourceVersion, ct);
    }

    private async Task<UploadCompletionRes?> RecoverClaimAsync(
        Guid sessionId,
        Guid targetId,
        Guid attempt,
        string? expectedVersion)
    {
        // Keep the attempt key recorded for cleanup even when a write or commit has an ambiguous result.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            var session = await metadata.FindSessionAsync(sessionId, timeout.Token);
            if (session is null)
                return null;

            var target = session.GetTarget(targetId);
            if (target.Published is { } published)
            {
                var file = await metadata.FindFileAsync(session.FileId, timeout.Token);
                return file is null ? null : await ReplayAsync(
                    session,
                    target,
                    published,
                    expectedVersion,
                    timeout.Token);
            }

            if (!session.Cleaning && target.Attempts.LastOrDefault() == attempt)
                await metadata.CommitAsync(
                    null,
                    null,
                    session,
                    session.SetTarget(target with { LeaseUntil = null }),
                    timeout.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Preserve the original failure. The durable lease expires if releasing it is interrupted.
        }

        return null;
    }

    private async Task<UploadCompletionRes> FindResultAsync(
        Guid sessionId,
        Guid targetId,
        string? expectedVersion,
        CancellationToken ct)
    {
        var session = await metadata.FindSessionAsync(sessionId, ct) ?? throw new FileOperationException(FileError.Expired);
        var target = session.GetTarget(targetId);
        return target.Published is { } published
            ? await ReplayAsync(session, target, published, expectedVersion, ct)
            : throw new FileOperationException(FileError.Conflict);
    }

    private static string? PublishedName(UploadTarget target, CatalogFile file, string mediaType)
    {
        if (mediaType == target.Content.MediaType)
            return target.Content.Name;

        var original = target.Content.Name ?? file.Name;
        var extension = MediaFormatCatalog.Extensions.FirstOrDefault(pair => pair.Value == mediaType).Key;
        return extension is null ? original : Path.ChangeExtension(original, extension);
    }

    private async Task<UploadCompletionRes> ReplayAsync(
        UploadSession session,
        UploadTarget target,
        Guid published,
        string? expectedVersion,
        CancellationToken ct)
    {
        if (expectedVersion is not null && expectedVersion != target.SourceObject?.VersionId)
            throw new FileOperationException(FileError.Conflict);

        if (session.Direct && expectedVersion is null && target.SourceObject is { } source)
        {
            var latest = await storage.StatAsync(SessionCatalog.StagingKey(session.Id, target.Id), ct);
            if (latest is not null && (latest.VersionId != source.VersionId || latest.ETag != source.ETag))
                throw new FileOperationException(FileError.Conflict);
        }

        return target.ToCompletion(session.FileId, published);
    }
}