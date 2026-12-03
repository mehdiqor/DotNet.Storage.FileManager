using FileManager.Application.Contracts.Files;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Domain.Entities;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions;

namespace FileManager.Application.Services.Uploads;

internal sealed class SessionCatalog(IMetadataStore metadata, IObjectStorage storage, FileUploadOptions options,
    FileLifecycleOptions lifecycle, TimeProvider clock)
{
    internal async Task<UploadSession> BeginAsync(FileActor actor, CatalogFile? existing, string retryKey, string purpose,
        string name, string? title, string fingerprint, bool direct, UploadContent? main, UploadContent? thumbnail,
        CancellationToken ct)
    {
        var identity = IntentHash.Compute(new { actor.OwnerScope, actor.Subject, File = existing?.Id, retryKey });
        if (await metadata.FindUploadAsync(identity, ct) is { } replay)
            return DemandReplay(replay, fingerprint);

        var now = clock.GetUtcNow();
        var file = existing ?? CatalogFile.Create(Guid.NewGuid(), actor.OwnerScope, purpose, name, title, now);
        var expires = now + options.SessionLifetime;
        var session = UploadSession.Create(file, ActorKey(actor), identity, fingerprint, storage.Identity, direct, expires,
            expires + lifecycle.CleanupLease, main, thumbnail);

        if (await metadata.CommitAsync(existing, file.Reserve(session.Id), null, session, ct))
            return session;

        var winner = await metadata.FindUploadAsync(identity, ct);
        return winner is null
            ? throw new FileOperationException(FileError.Conflict)
            : DemandReplay(winner, fingerprint);
    }

    internal async Task<UploadSession> FindAsync(FileActor actor, CatalogFile file, Guid id, CancellationToken ct)
    {
        var session = await metadata.FindSessionAsync(id, ct);
        if (session is null || session.FileId != file.Id || !session.Direct || session.ActorKey != ActorKey(actor))
            throw new FileOperationException(FileError.NotFound);

        return session;
    }

    internal async Task<UploadSessionRes> DescribeAsync(CatalogFile file, UploadSession session, CancellationToken ct)
    {
        var links = new Dictionary<Guid, Uri>();
        if (session.Direct && !session.Canceled && !session.Cleaning && session.ExpiresAt > clock.GetUtcNow() &&
            file.State is not (Domain.Enums.FileLifecycle.Deleting or Domain.Enums.FileLifecycle.Deleted) &&
            session.Store == storage.Identity)
        {
            foreach (var target in session.Targets().Where(target => target.Published is null))
                links.Add(target.Id, await storage.SignAsync(StagingKey(session.Id, target.Id), ObjectLinkAccess.Write,
                    session.ExpiresAt, target.Content.MediaType, ct));
        }

        return session.ToResponse(links);
    }

    private static string ActorKey(FileActor actor) => IntentHash.Compute(actor);

    internal static string StagingKey(Guid session, Guid target) => $"staging/{session:N}/{target:N}";
    internal static string FinalKey(Guid file, Guid attempt) => $"files/{file:N}/{attempt:N}";

    private UploadSession DemandReplay(UploadSession session, string fingerprint)
    {
        if (session.Fingerprint != fingerprint || session.Store != storage.Identity)
            throw new FileOperationException(FileError.Conflict);
        if (session.ExpiresAt <= clock.GetUtcNow())
            throw new FileOperationException(FileError.Expired);

        return session;
    }
}