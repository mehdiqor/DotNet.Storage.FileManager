using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Files;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Entities;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions;

namespace FileManager.Application.Services;

internal sealed class FileService(IMetadataStore metadata, IObjectStorage storage, FileAccess access,
    StreamUploads streams, SessionCatalog sessions, UploadFinalizer finalizer, UploadValidation validation,
    CatalogCleanup cleanup, FileLifecycleOptions lifecycle, TimeProvider clock, FilePorterLog<FileService> log) : IFileService
{
    public async Task<UploadCompletionRes> UploadAsync(FileActor actor, StreamUpload request, CancellationToken cancellationToken)
    {
        log.Start(nameof(UploadAsync));
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);

        var results = await streams.UploadAsync(actor, null, request.IdempotencyKey, request.Purpose, request.Name,
            request.Title, new StreamUploadPart(request.Content, request.Upload), request.Thumbnail, cancellationToken);

        log.Done(nameof(UploadAsync), results[0].FileId);
        return results[0];
    }

    public async Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(FileActor actor, Guid fileId,
        StreamReplacement request, CancellationToken cancellationToken)
    {
        log.Start(nameof(ReplaceStreamsAsync), fileId);
        var file = await FindReplacementAsync(actor, fileId, cancellationToken);
        var results = await streams.UploadAsync(actor, file, RetryKey(request.SessionId), file.Purpose, file.Name, file.Title,
            request.Main, request.Thumbnail, cancellationToken);

        log.Done(nameof(ReplaceStreamsAsync), fileId);
        return results;
    }

    public async Task<UploadSessionRes> BeginAsync(FileActor actor, DirectUpload request, CancellationToken cancellationToken)
    {
        log.Start(nameof(BeginAsync));
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);
        validation.ValidateIntent(request.IdempotencyKey, request.Name, request.Title, request.Main, request.Thumbnail, request.Purpose);
        RequireLinks();

        var session = await sessions.BeginAsync(actor, null, request.IdempotencyKey, request.Purpose, request.Name, request.Title,
            IntentHash.Compute(request), true, request.Main, request.Thumbnail, cancellationToken);
        var file = await metadata.FindFileAsync(session.FileId, cancellationToken)
            ?? throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(BeginAsync), file.Id, session.Id);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task<UploadSessionRes> BeginReplacementAsync(FileActor actor, Guid fileId,
        ReplaceUpload request, CancellationToken cancellationToken)
    {
        log.Start(nameof(BeginReplacementAsync), fileId);
        var file = await FindReplacementAsync(actor, fileId, cancellationToken);
        var key = RetryKey(request.SessionId);
        validation.ValidateIntent(key, file.Name, file.Title, request.Main, request.Thumbnail, file.Purpose);
        RequireLinks();

        var session = await sessions.BeginAsync(actor, file, key, file.Purpose, file.Name, file.Title,
            IntentHash.Compute(request), true, request.Main, request.Thumbnail, cancellationToken);

        log.Done(nameof(BeginReplacementAsync), fileId, session.Id);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task<UploadSessionRes> GetSessionAsync(FileActor actor, Guid fileId, Guid sessionId, CancellationToken cancellationToken)
    {
        log.Read(nameof(GetSessionAsync), fileId, sessionId);
        var file = await access.FindAsync(actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var session = await sessions.FindAsync(actor, file, sessionId, cancellationToken);
        return await sessions.DescribeAsync(file, session, cancellationToken);
    }

    public async Task CancelSessionAsync(FileActor actor, Guid fileId, Guid sessionId, CancellationToken cancellationToken)
    {
        log.Start(nameof(CancelSessionAsync), fileId, sessionId);
        var file = await access.FindAsync(actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var session = await sessions.FindAsync(actor, file, sessionId, cancellationToken);
        if (session.Canceled || session.Complete)
            return;

        var next = file.ActiveSession == sessionId
            ? file with
            {
                ActiveSession = null,
                State = file.State == FileLifecycle.Pending ? FileLifecycle.Deleting : file.State,
                DeleteAfter = file.State == FileLifecycle.Pending ? session.CleanupAt : file.DeleteAfter
            }
            : file;
        if (!await metadata.CommitAsync(file, next, session, session with { Canceled = true }, cancellationToken))
            throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(CancelSessionAsync), fileId, sessionId);
    }

    public async Task<UploadCompletionRes> CompleteAsync(FileActor actor, Guid fileId, Guid sessionId, Guid targetId,
        string? expectedVersion, CancellationToken cancellationToken)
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
        var file = await FindAvailableAsync(actor, fileId, cancellationToken);
        return file.ToResponse();
    }

    public async Task<FilePage> ListAsync(FileActor actor, int limit, Guid? after, CancellationToken cancellationToken)
    {
        log.Read(nameof(ListAsync));
        DemandLimit(limit);
        await access.DemandAsync(actor, FilePermission.Read, actor.OwnerScope, null, null, cancellationToken);

        var results = new List<FileRes>(limit);
        while (true)
        {
            var page = await metadata.ListAsync(actor.OwnerScope, after, limit, cancellationToken);
            foreach (var file in page)
            {
                if (await access.AllowsAsync(actor, FilePermission.Read, file.OwnerScope, file.Id, file.Purpose, cancellationToken))
                    results.Add(file.ToResponse());
                if (results.Count == limit)
                    return results.ToPage(file.Id);
            }

            if (page.Count < limit)
                return results.ToPage(null);

            after = page[^1].Id;
        }
    }

    public async Task<FileDownload> OpenAsync(FileActor actor, Guid fileId, RepresentationSlot slot, ObjectRange? range,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(OpenAsync), fileId);
        var file = await FindAvailableAsync(actor, fileId, cancellationToken);
        var representation = Readable(file, slot, signed: false);
        var length = representation.Object.Length;
        if (range is { } part && (part.Start < 0 || part.Start >= length || part.End < part.Start || part.End >= length))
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

    public async Task<Uri> GetLinkAsync(FileActor actor, Guid fileId, TimeSpan lifetime, RepresentationSlot slot,
        CancellationToken cancellationToken)
    {
        log.Read(nameof(GetLinkAsync), fileId);
        var issuedAt = clock.GetUtcNow();
        if (lifetime <= TimeSpan.Zero || lifetime > lifecycle.MaximumDownloadLinkLifetime)
            throw new FileOperationException(FileError.InvalidRequest);
        RequireLinks();

        var file = await FindAvailableAsync(actor, fileId, cancellationToken);
        var representation = Readable(file, slot, signed: true);
        var stored = await storage.StatAsync(representation.Key, cancellationToken, representation.Object.VersionId);
        if (stored is null || stored.Length != representation.Object.Length ||
            representation.Object.ETag is { } tag && stored.ETag != tag)
            throw new FileOperationException(FileError.Unavailable);

        var link = await storage.SignDownloadAsync(representation.Key, issuedAt + lifetime, representation.MediaType,
            representation.Name ?? file.Name, cancellationToken, representation.Object.VersionId);
        await RecheckAsync(actor, fileId, slot, representation.Id, signed: true, cancellationToken);
        return link;
    }

    public async Task DeleteAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken)
    {
        log.Start(nameof(DeleteAsync), fileId);
        var file = await access.FindAsync(actor, fileId, FilePermission.Delete, cancellationToken);
        if (file.State is FileLifecycle.Deleting or FileLifecycle.Deleted)
            return;

        var next = file with
        {
            State = FileLifecycle.Deleting, ActiveSession = null, DeleteAfter = clock.GetUtcNow() + lifecycle.CleanupGracePeriod
        };
        if (!await metadata.CommitAsync(file, next, null, null, cancellationToken))
            throw new FileOperationException(FileError.Conflict);

        log.Done(nameof(DeleteAsync), fileId);
    }

    public async Task<int> CleanupAsync(FileActor actor, int limit, CancellationToken cancellationToken)
    {
        log.Start(nameof(CleanupAsync));
        DemandLimit(limit);
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);

        var count = await cleanup.RunAsync(actor.OwnerScope, limit, cancellationToken);

        log.Done(nameof(CleanupAsync));
        return count;
    }

    private async Task<CatalogFile> FindReplacementAsync(FileActor actor, Guid id, CancellationToken ct)
    {
        var file = await access.FindAsync(actor, id, FilePermission.Edit, ct);
        return file.State == FileLifecycle.Available ? file : throw new FileOperationException(FileError.Unavailable);
    }

    private async Task<CatalogFile> FindAvailableAsync(FileActor actor, Guid id, CancellationToken ct)
    {
        var file = await access.FindAsync(actor, id, FilePermission.Read, ct);
        return file.State == FileLifecycle.Available ? file : throw new FileOperationException(FileError.NotFound);
    }

    private Representation Readable(CatalogFile file, RepresentationSlot slot, bool signed)
    {
        var representation = file.GetSlot(slot);
        if (representation is null || storage.Identity != representation.Store ||
            representation.Scan?.Verdict == ScanVerdict.Infected ||
            signed && representation.Scan?.Verdict == ScanVerdict.Unscanned)
            throw new FileOperationException(FileError.Unavailable);

        return representation;
    }

    private async Task RecheckAsync(FileActor actor, Guid fileId, RepresentationSlot slot, Guid expected, bool signed,
        CancellationToken ct)
    {
        var file = await FindAvailableAsync(actor, fileId, ct);
        if (Readable(file, slot, signed).Id != expected)
            throw new FileOperationException(FileError.Conflict);
    }

    private void RequireLinks()
    {
        if (!storage.SupportsPrivateLinks)
            throw new FileOperationException(FileError.PrivateLinksUnsupported);
    }

    private static void DemandLimit(int limit)
    {
        if (limit is < 1 or > 1000)
            throw new FileOperationException(FileError.InvalidRequest);
    }

    private static string RetryKey(Guid id) =>
        id == Guid.Empty ? throw new FileOperationException(FileError.InvalidUpload) : id.ToString("N");
}