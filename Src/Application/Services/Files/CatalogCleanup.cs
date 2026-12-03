using FileManager.Application.Interfaces;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Entities;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;

namespace FileManager.Application.Services.Files;

internal sealed class CatalogCleanup(IMetadataStore metadata, IObjectStorage storage, TimeProvider clock)
{
    internal async Task<int> RunAsync(string scope, int limit, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var count = 0;
        var sessions = await metadata.DueSessionsAsync(scope, now, limit, ct);
        foreach (var session in sessions)
        {
            if (await CleanSessionAsync(session, ct))
                count++;
        }

        if (sessions.Count == limit)
            return count;

        var deletes = await metadata.DueDeletionsAsync(scope, now, limit - sessions.Count, ct);
        foreach (var file in deletes)
        {
            if (await CleanFileAsync(file, ct))
                count++;
        }

        return count;
    }

    private async Task<bool> CleanSessionAsync(UploadSession session, CancellationToken ct)
    {
        if (session.Store != storage.Identity)
            throw new FileOperationException(FileError.Unavailable);

        // Fence the session before touching attempt keys. A delayed publisher with the previous revision must lose.
        if (!session.Cleaning)
        {
            if (!await metadata.CommitAsync(null, null, session, session with { Cleaning = true }, ct))
                return false;

            var claimed = await metadata.FindSessionAsync(session.Id, ct);
            if (claimed is null)
                return false;

            session = claimed;
        }

        var file = await metadata.FindFileAsync(session.FileId, ct);
        if (file is null)
            return false;

        foreach (var target in session.Targets())
        {
            if (session.Direct)
                await storage.PurgeAsync(SessionCatalog.StagingKey(session.Id, target.Id), ct);

            foreach (var attempt in target.Attempts.Where(attempt => attempt != target.Published))
                await storage.PurgeAsync(SessionCatalog.FinalKey(file.Id, attempt), ct);

            await DeleteAsync(target.Retired, ct);
        }

        var next = file with { SessionCount = file.SessionCount - 1 };
        if (next.ActiveSession == session.Id)
        {
            next = next with { ActiveSession = null };
            if (next.State == FileLifecycle.Pending)
                next = next with { State = FileLifecycle.Deleting, DeleteAfter = clock.GetUtcNow() };
        }

        return await metadata.CommitAsync(file, next is { State: FileLifecycle.Deleted, SessionCount: 0 } ? null : next,
            session, null, ct);
    }

    private async Task<bool> CleanFileAsync(CatalogFile file, CancellationToken ct)
    {
        await DeleteAsync(file.Main, ct);
        await DeleteAsync(file.Thumbnail, ct);

        var next = file.SessionCount == 0 ? null : file with
        {
            Main = null, Thumbnail = null, State = FileLifecycle.Deleted, DeleteAfter = null
        };
        return await metadata.CommitAsync(file, next, null, null, ct);
    }

    private async Task DeleteAsync(Representation? representation, CancellationToken ct)
    {
        if (representation is null)
            return;
        if (representation.Store != storage.Identity)
            throw new FileOperationException(FileError.Unavailable);

        await storage.PurgeAsync(representation.Key, ct);
    }
}