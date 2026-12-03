using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Files;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces;
using FilePorter.Application.Services.Files;
using FilePorter.Application.Services.Uploads;
using FilePorter.Application.Validators;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;

namespace FilePorter.Application.Services;

internal sealed class FileService(
    IMetadataStore metadata,
    IObjectStorage storage,
    FileAccess access,
    StreamUploads streams,
    SessionCatalog sessions,
    UploadFinalizer finalizer,
    UploadValidation validation,
    CatalogCleanup cleanup,
    FileLifecycleOptions lifecycle,
    TimeProvider clock,
    FilePorterLog<FileService> log) : IFileService
{
    public async Task<UploadCompletionRes> UploadAsync(
        FileActor actor,
        StreamUpload request,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(UploadAsync));
        await access.DemandScopeAsync(actor, FilePermission.Upload, cancellationToken, request.Purpose);

        var results = await streams.UploadAsync(
            actor,
            null,
            request.IdempotencyKey,
            request.Purpose,
            request.Name,
            request.Title,
            new StreamUploadPart(request.Content, request.Upload),
            request.Thumbnail,
            cancellationToken);

        log.Done(nameof(UploadAsync), results[0].FileId);
        return results[0];
    }

    public async Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
        FileActor actor,
        Guid fileId,
        StreamReplacement request,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(ReplaceStreamsAsync), fileId);
        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Edit, cancellationToken);
        var retryKey = FileRequestValidation.ReplacementKey(request.SessionId);

        var results = await streams.UploadAsync(
            actor,
            file,
            retryKey,
            file.Purpose,
            file.Name,
            file.Title,
            request.Main,
            request.Thumbnail,
            cancellationToken);

        log.Done(nameof(ReplaceStreamsAsync), fileId);
        return results;
    }

    public async Task<UploadSessionRes> BeginAsync(
        FileActor actor,
        DirectUpload request,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(BeginAsync));
        await access.DemandScopeAsync(actor, FilePermission.Upload, cancellationToken, request.Purpose);
        validation.ValidateIntent(
            request.IdempotencyKey,
            request.Name,
            request.Title,
            request.Main,
            request.Thumbnail,
            request.Purpose);
        storage.RequirePrivateLinks();

        var session = await sessions.BeginAsync(
            actor,
            null,
            request.IdempotencyKey,
            request.Purpose,
            request.Name,
            request.Title,
            IntentHash.Compute(request),
            true,
            request.Main,
            request.Thumbnail,
            cancellationToken);
        var file = await metadata.FindFileAsync(session.FileId, cancellationToken)
            ?? throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(BeginAsync), file.Id, session.Id);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task<UploadSessionRes> BeginReplacementAsync(
        FileActor actor,
        Guid fileId,
        ReplaceUpload request,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(BeginReplacementAsync), fileId);
        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Edit, cancellationToken);
        var key = FileRequestValidation.ReplacementKey(request.SessionId);
        validation.ValidateIntent(key, file.Name, file.Title, request.Main, request.Thumbnail, file.Purpose);
        storage.RequirePrivateLinks();

        var session = await sessions.BeginAsync(
            actor,
            file,
            key,
            file.Purpose,
            file.Name,
            file.Title,
            IntentHash.Compute(request),
            true,
            request.Main,
            request.Thumbnail,
            cancellationToken);

        log.Done(nameof(BeginReplacementAsync), fileId, session.Id);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task<UploadSessionRes> GetSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(GetSessionAsync), fileId, sessionId);
        var file = await access.FindAsync(actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var session = await sessions.FindAsync(actor, file, sessionId, cancellationToken);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task CancelSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(CancelSessionAsync), fileId, sessionId);
        var file = await access.FindAsync(actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var session = await sessions.FindAsync(actor, file, sessionId, cancellationToken);

        if (session.Canceled || session.Complete)
            return;

        var next = file.ReleaseSession(session.Id, session.CleanupAt);

        if (!await metadata.CommitAsync(file, next, session, session with { Canceled = true }, cancellationToken))
            throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(CancelSessionAsync), fileId, sessionId);
    }

    public async Task<UploadCompletionRes> CompleteAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        Guid targetId,
        string? expectedVersion,
        CancellationToken cancellationToken)
    {
        log.Start(nameof(CompleteAsync), fileId, sessionId);
        var file = await access.FindAsync(actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var session = await sessions.FindAsync(actor, file, sessionId, cancellationToken);

        var result = await finalizer.PublishAsync(file, session, targetId, null, expectedVersion, cancellationToken);

        log.Done(nameof(CompleteAsync), fileId, sessionId);
        return result;
    }

    public async Task<FileRes> GetAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken)
    {
        log.Read(nameof(GetAsync), fileId);
        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Read, cancellationToken);
        return file.ToResponse();
    }

    public async Task<FilePage> ListAsync(
        FileActor actor,
        int limit,
        Guid? after,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(ListAsync));
        FileRequestValidation.ValidateLimit(limit);
        await access.DemandScopeAsync(actor, FilePermission.Read, cancellationToken);

        var results = new List<FileRes>(limit);
        while (true)
        {
            var page = await metadata.ListAsync(actor.OwnerScope, after, limit, cancellationToken);
            foreach (var file in page)
            {
                if (!await access.AllowsAsync(actor, file, FilePermission.Read, cancellationToken))
                    continue;

                results.Add(file.ToResponse());
                if (results.Count == limit)
                    return results.ToPage(file.Id);
            }

            if (page.Count < limit)
                return results.ToPage(null);

            after = page[^1].Id;
        }
    }

    public async Task<FileDownload> OpenAsync(
        FileActor actor,
        Guid fileId,
        RepresentationSlot slot,
        ObjectRange? range,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(OpenAsync), fileId);
        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Read, cancellationToken);
        var representation = file.GetReadableSlot(slot, storage.Identity, signed: false);

        var length = representation.Object.Length;
        if (range is { } part && !part.Fits(length))
            throw new FileOperationException(FileError.InvalidRange, length);

        var read = await storage.OpenAsync(representation.Key, range, representation.Object, cancellationToken);
        try
        {
            await RecheckAsync(actor, fileId, slot, representation.Id, signed: false, cancellationToken);
            return file.ToDownload(representation, read, range);
        }
        catch
        {
            await read.DisposeAsync();
            throw;
        }
    }

    public async Task<Uri> GetLinkAsync(
        FileActor actor,
        Guid fileId,
        TimeSpan lifetime,
        RepresentationSlot slot,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(GetLinkAsync), fileId);
        var issuedAt = clock.GetUtcNow();

        if (lifetime <= TimeSpan.Zero || lifetime > lifecycle.MaximumDownloadLinkLifetime)
            throw new FileOperationException(FileError.InvalidRequest);
        storage.RequirePrivateLinks();

        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Read, cancellationToken);
        var representation = file.GetReadableSlot(slot, storage.Identity, signed: true);
        await storage.StatVerifiedAsync(representation, cancellationToken);

        var link = await storage.SignDownloadAsync(
            representation.Key,
            issuedAt + lifetime,
            representation.MediaType,
            representation.Name ?? file.Name,
            cancellationToken,
            representation.Object.VersionId);
        await RecheckAsync(actor, fileId, slot, representation.Id, signed: true, cancellationToken);

        return link;
    }

    public async Task DeleteAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken)
    {
        log.Start(nameof(DeleteAsync), fileId);
        var file = await access.FindAsync(actor, fileId, FilePermission.Delete, cancellationToken);

        if (file.State is FileLifecycle.Deleting or FileLifecycle.Deleted)
            return;

        var next = file.RequestDeletion(clock.GetUtcNow() + lifecycle.CleanupGracePeriod);

        if (!await metadata.CommitAsync(file, next, null, null, cancellationToken))
            throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(DeleteAsync), fileId);
    }

    public async Task<int> CleanupAsync(FileActor actor, int limit, CancellationToken cancellationToken)
    {
        log.Start(nameof(CleanupAsync));
        FileRequestValidation.ValidateLimit(limit);
        await access.DemandScopeAsync(actor, FilePermission.Maintain, cancellationToken);

        var count = await cleanup.RunAsync(actor.OwnerScope, limit, cancellationToken);

        log.Done(nameof(CleanupAsync));
        return count;
    }

    private async Task RecheckAsync(
        FileActor actor,
        Guid fileId,
        RepresentationSlot slot,
        Guid expected,
        bool signed,
        CancellationToken ct)
    {
        var file = await access.FindAvailableAsync(actor, fileId, FilePermission.Read, ct);
        if (file.GetReadableSlot(slot, storage.Identity, signed).Id != expected)
            throw new FileOperationException(FileError.Conflict);
    }
}