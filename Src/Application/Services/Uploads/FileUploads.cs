using System.Collections.Immutable;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Uploads;
using FileManager.Application.Services.Operations;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Uploads;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Uploads;

internal sealed class FileUploads(IMetadataStore metadata, IObjectStorage storage, StorageLocations locations, FileAccess access,
    UploadValidation validation, UploadSpool spool, BlobPublisher publisher, FileUploadOptions options,
    TimeProvider clock, ILogger<FileUploads>? logger = null) : IFileUploads
{
    private readonly ILogger<FileUploads> _logger = logger ?? NullLogger<FileUploads>.Instance;

    public async Task<UploadCompletionRes> UploadAsync(
        FileActor actor, StreamUpload request, CancellationToken cancellationToken = default)
    {
        var result = await UploadRepresentationsAsync(actor, request, cancellationToken);
        return result[0];
    }

    public async Task<IReadOnlyList<UploadCompletionRes>> UploadRepresentationsAsync(
        FileActor actor, StreamUpload request, CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);
        validation.ValidateName(request.Name, request.Title);
        var purpose = validation.GetPurpose(request.Purpose);

        await using var main = await VerifyAsync(new(request.Content, request.Upload), purpose, cancellationToken);
        await using var thumbnail = await VerifyAsync(request.Thumbnail, purpose, cancellationToken);
        var expected = Describe(request.Upload, main);
        var preview = Describe(request.Thumbnail?.Upload, thumbnail);
        var fingerprint = preview is null
            ? IntentHash.Compute(new { request.Purpose, request.Name, request.Title, Content = expected, Direct = false })
            : IntentHash.Compute(new { request.Purpose, request.Name, request.Title, Content = expected, Thumbnail = preview, Direct = false });

        var batch = CreateBatch(Guid.NewGuid(), fingerprint, false, expected, preview);
        var file = await GetOrClaimAsync(actor, request.IdempotencyKey, request.Purpose, request.Name,
            request.Title, batch, cancellationToken);

        return await PublishStreamsAsync(file, file.Uploads[0], main, thumbnail, purpose, cancellationToken);
    }

    public async Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
        FileActor actor, Guid fileId, StreamReplacement request, CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        if (request.SessionId == Guid.Empty || (request.Main is null && request.Thumbnail is null))
            throw new FileOperationException(FileError.InvalidUpload);

        var purpose = validation.GetPurpose(file.Upload.Purpose);
        await using var main = await VerifyAsync(request.Main, purpose, cancellationToken);
        await using var thumbnail = await VerifyAsync(request.Thumbnail, purpose, cancellationToken);
        var expected = Describe(request.Main?.Upload, main);
        var preview = Describe(request.Thumbnail?.Upload, thumbnail);
        var fingerprint = IntentHash.Compute(new { request.SessionId, Main = expected, Thumbnail = preview, Direct = false });
        var batch = CreateBatch(request.SessionId, fingerprint, false, expected, preview);
        var replacement = await ClaimReplacementAsync(actor, file, batch, cancellationToken);

        return await PublishStreamsAsync(replacement.File, replacement.Batch, main, thumbnail, purpose, cancellationToken);
    }

    public async Task<UploadSessionRes> BeginAsync(
        FileActor actor, DirectUpload request, CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);
        RequirePrivateLinks();
        validation.ValidateName(request.Name, request.Title);
        var purpose = validation.GetPurpose(request.Purpose);
        validation.ValidateContent(request.Main, purpose);
        if (request.Thumbnail is { } thumbnail)
            validation.ValidateContent(thumbnail, purpose);

        var batch = CreateBatch(Guid.NewGuid(), IntentHash.Compute(request), true, request.Main, request.Thumbnail);
        var file = await GetOrClaimAsync(actor, request.IdempotencyKey, request.Purpose, request.Name, request.Title,
            batch, cancellationToken);
        return await BuildSessionAsync(file, file.Uploads[0], cancellationToken);
    }

    public async Task<UploadSessionRes> BeginReplacementAsync(FileActor actor, Guid fileId, ReplaceUpload request,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        RequirePrivateLinks();
        if (request.SessionId == Guid.Empty || (request.Main is null && request.Thumbnail is null))
            throw new FileOperationException(FileError.InvalidUpload);

        var purpose = validation.GetPurpose(file.Upload.Purpose);
        if (request.Main is { } main)
            validation.ValidateContent(main, purpose);
        if (request.Thumbnail is { } thumbnail)
            validation.ValidateContent(thumbnail, purpose);

        var fingerprint = IntentHash.Compute(request);
        var batch = CreateBatch(request.SessionId, fingerprint, true, request.Main, request.Thumbnail);
        var replacement = await ClaimReplacementAsync(actor, file, batch, cancellationToken);
        return await BuildSessionAsync(replacement.File, replacement.Batch, cancellationToken);
    }

    public async Task<UploadSessionRes> GetSessionAsync(FileActor actor, Guid fileId, Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var batch = FindDirectBatch(file, sessionId);
        return await BuildSessionAsync(file, batch, cancellationToken);
    }

    public async Task CancelSessionAsync(FileActor actor, Guid fileId, Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var batch = FindDirectBatch(file, sessionId);
        if (batch.Canceled)
            return;

        _logger.LogInformation("Canceling upload session {SessionId} for file {FileId}", sessionId, fileId);
        var result = await metadata.ApplyAsync(new CancelUploadBatch(fileId, Guid.NewGuid(), file.Revision,
            clock.GetUtcNow(), sessionId), cancellationToken);
        if (result.Outcome != MetadataOutcome.Applied)
        {
            var latest = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
            if (!FindDirectBatch(latest, sessionId).Canceled)
                throw new FileOperationException(FileError.Conflict);
        }

        _logger.LogInformation("Canceled upload session {SessionId} for file {FileId}", sessionId, fileId);
    }

    public async Task<UploadCompletionRes> CompleteAsync(FileActor actor, Guid fileId, Guid sessionId, Guid targetId,
        string? expectedVersion = null, CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        return await CompleteTargetAsync(file, sessionId, targetId, expectedVersion, cancellationToken);
    }

    public async Task<UploadCompletionRes> AcceptNotificationAsync(FileActor actor, UploadNotice notice,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, notice.FileId, FilePermission.NotifyUpload, cancellationToken);
        var (batch, _) = FindTarget(file, notice.SessionId, notice.TargetId);
        if (notice.Store != Stage(batch).Identity || string.IsNullOrWhiteSpace(notice.Version) ||
            notice.Key != StageKey(notice.FileId, notice.SessionId, notice.TargetId))
            throw new FileOperationException(FileError.InvalidUpload);

        return await CompleteTargetAsync(file, notice.SessionId, notice.TargetId, notice.Version, cancellationToken);
    }

    public async Task EditAsync(FileActor actor, Guid fileId, FileMetadataEdit request,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        validation.ValidateName(request.Name, request.Title);
        if (request.OperationId == Guid.Empty || request.ExpectedRevision <= 0 ||
            request.OccurredAt.Offset != TimeSpan.Zero)
            throw new FileOperationException(FileError.InvalidUpload);

        if (request.ExpectedRevision > file.Revision)
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Editing file metadata {FileId}", file.Id);
        var result = await metadata.ApplyAsync(new EditFileMetadata(fileId, request.OperationId,
            request.ExpectedRevision, request.OccurredAt, request.Name, request.Title), cancellationToken);
        if (result.Outcome is not (MetadataOutcome.Applied or MetadataOutcome.Replayed))
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Edited file metadata {FileId}", file.Id);
    }

    public async Task<UploadReconciliationResult> ReconcileAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var files = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var completed = 0;

        foreach (var file in files)
        {
            if (file.Upload.IsContentAnchor || file.Upload.OwnerScope != actor.OwnerScope)
                continue;

            foreach (var batch in file.Uploads)
            {
                foreach (var target in batch.Targets)
                {
                    var now = clock.GetUtcNow();
                    if (batch.ExpiresAt.AddMinutes(1) <= now)
                    {
                        await Stage(batch).DeleteAsync(StageKey(file.Id, batch.Id, target.Id), cancellationToken);
                    }
                    else if (!batch.Canceled && batch.ExpiresAt > now && target.PublishedBlobId is null &&
                             file.State is FileLifecycle.Pending or FileLifecycle.Available)
                    {
                        try
                        {
                            await CompleteTargetAsync(file, batch.Id, target.Id, null, cancellationToken);
                            completed++;
                        }
                        catch (FileOperationException exception) when (exception.Code is FileError.Unavailable or
                            FileError.LengthMismatch or FileError.DigestMismatch or FileError.SignatureMismatch or
                            FileError.InvalidUpload or FileError.TooLarge or FileError.Expired or FileError.Conflict)
                        {
                            // The client may still replace an invalid staging object before expiry.
                        }
                    }
                }
            }
        }

        return new(completed, files.Count == limit ? files[^1].Id : null);
    }

    private async Task<(FileSnapshot File, UploadBatch Batch)> ClaimReplacementAsync(
        FileActor actor, FileSnapshot file, UploadBatch batch, CancellationToken cancellationToken)
    {
        var fileId = file.Id;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var existing = file.Uploads.FirstOrDefault(value => value.Id == batch.Id);
            if (existing is not null)
            {
                if (existing.Fingerprint != batch.Fingerprint)
                    throw new FileOperationException(FileError.Conflict);

                return (file, existing);
            }

            _logger.LogInformation("Starting replacement session {SessionId} for file {FileId}", batch.Id, fileId);
            var result = await metadata.ApplyAsync(new BeginUploadBatch(fileId, Guid.NewGuid(), file.Revision,
                clock.GetUtcNow(), batch), cancellationToken);
            if (result.Outcome == MetadataOutcome.Applied)
            {
                _logger.LogInformation("Started replacement session {SessionId} for file {FileId}", batch.Id, fileId);
                var latest = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
                return (latest, batch);
            }

            if (result.Outcome != MetadataOutcome.Conflict)
                break;

            file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        }

        throw new FileOperationException(FileError.Conflict);
    }

    private async Task<VerifiedUpload?> VerifyAsync(StreamUploadPart? part, UploadPurpose purpose, CancellationToken ct)
    {
        if (part is null)
            return null;

        validation.ValidateContent(part.Upload, purpose);
        return await spool.VerifyAsync(part.Content, part.Upload, purpose, ct);
    }

    private static UploadContent? Describe(UploadContent? declared, VerifiedUpload? verified) =>
        declared is not null && verified is not null
            ? declared with { DeclaredLength = verified.Length, Sha256 = verified.Digest }
            : null;

    private async Task<IReadOnlyList<UploadCompletionRes>> PublishStreamsAsync(FileSnapshot file, UploadBatch batch,
        VerifiedUpload? main, VerifiedUpload? thumbnail, UploadPurpose purpose, CancellationToken ct)
    {
        var results = new List<UploadCompletionRes>(batch.Targets.Length);
        foreach (var target in batch.Targets)
        {
            if (target.PublishedBlobId is { } blob)
            {
                results.Add(target.ToResponse(file.Id, blob));
                continue;
            }

            DemandActive(file, batch);
            var content = (target.Slot == RepresentationSlot.Main ? main : thumbnail)
                ?? throw new FileOperationException(FileError.InvalidUpload);
            await Stage(batch).PutAsync(StageKey(file.Id, batch.Id, target.Id), content.Stream, content.Length,
                target.MediaType, ct);
            results.Add(await PublishAsync(file, batch, target, content, purpose, null, ct));
        }

        return results;
    }

    private async Task<FileSnapshot> GetOrClaimAsync(FileActor actor, string key, string purpose, string name,
        string? title, UploadBatch batch, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new FileOperationException(FileError.InvalidUpload);

        var callerKey = IntentHash.Compute(new { actor.Subject, Key = key });
        var file = await metadata.FindUploadAsync(actor.OwnerScope, callerKey, ct);
        if (file is null)
        {
            _logger.LogInformation("Claiming upload session {SessionId}", batch.Id);
            var session = new UploadSession(actor.OwnerScope, callerKey, purpose, name, batch.ExpiresAt, title);
            await metadata.ApplyAsync(new ClaimUpload(Guid.NewGuid(), Guid.NewGuid(), clock.GetUtcNow(), session) { Batch = batch }, ct);
            file = await metadata.FindUploadAsync(actor.OwnerScope, callerKey, ct);
            if (file is not null)
                _logger.LogInformation("Resolved upload claim for file {FileId}", file.Id);
        }

        if (file is null || file.Uploads.IsEmpty || file.Uploads[0].Fingerprint != batch.Fingerprint)
            throw new FileOperationException(FileError.Conflict);

        await access.DemandAsync(actor, FilePermission.Upload, file.Upload.OwnerScope, file.Id, file.Upload.Purpose, ct);
        return file;
    }

    private async Task<UploadCompletionRes> CompleteTargetAsync(FileSnapshot file, Guid sessionId, Guid targetId,
        string? expectedVersion, CancellationToken ct)
    {
        var (batch, target) = FindTarget(file, sessionId, targetId);
        if (target.PublishedBlobId is { } blob)
        {
            if (expectedVersion is not null && !SameVersion(expectedVersion, target.ObjectVersion))
                throw new FileOperationException(FileError.Conflict);
            return target.ToResponse(file.Id, blob);
        }

        DemandActive(file, batch);
        var key = StageKey(file.Id, sessionId, targetId);
        var bucket = Stage(batch);
        var staged = await bucket.StatAsync(key, ct) ?? throw new FileOperationException(FileError.Unavailable);
        if (expectedVersion is not null &&
            !SameVersion(expectedVersion, staged.VersionId) && !SameVersion(expectedVersion, staged.ETag))
            throw new FileOperationException(FileError.Conflict);
        if (batch.Direct && string.IsNullOrEmpty(staged.VersionId) && string.IsNullOrEmpty(staged.ETag))
            throw new FileOperationException(FileError.Unavailable);

        var version = expectedVersion ?? staged.VersionId ?? staged.ETag;
        try
        {
            var purpose = validation.GetPurpose(file.Upload.Purpose);
            var expected = new UploadContent(target.MediaType, target.DeclaredLength, target.DeclaredDigest, target.Name, target.Title);
            validation.ValidateContent(expected, purpose);
            if (staged.Length > purpose.MaximumBytes)
                throw new FileOperationException(FileError.TooLarge);
            if (expected.DeclaredLength is { } exact && exact != staged.Length)
                throw new FileOperationException(FileError.LengthMismatch);

            await using var source = await bucket.OpenAsync(key, expected: staged, cancellationToken: ct);
            await using var verified = await spool.VerifyAsync(source.Content,
                expected with { DeclaredLength = staged.Length }, purpose, ct);
            return await PublishAsync(file, batch, target, verified, purpose, version, ct);
        }
        catch (FileOperationException exception) when (version is not null &&
            exception.Code is FileError.TooLarge or FileError.LengthMismatch or FileError.DigestMismatch or
                FileError.SignatureMismatch or FileError.InvalidUpload)
        {
            if (metadata.Capabilities.HasFlag(MetadataCapabilities.EventCapture))
            {
                await metadata.ApplyAsync(new RejectUploadTarget(file.Id, Guid.NewGuid(), file.Revision,
                    clock.GetUtcNow(), batch.Id, target.Id, version.Trim('"')), ct);
            }

            throw;
        }
    }

    private async Task<UploadCompletionRes> PublishAsync(FileSnapshot file, UploadBatch batch, UploadTargetState target,
        VerifiedUpload verified, UploadPurpose purpose, string? version, CancellationToken ct)
    {
        _logger.LogInformation("Publishing file {FileId} target {TargetId}", file.Id, target.Id);
        var blob = await publisher.PublishAsync(file, target, verified, purpose.ReuseVerifiedContent, ct);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (latestBatch, latestTarget) = FindTarget(file, batch.Id, target.Id);
            if (latestTarget.PublishedBlobId is { } existing)
            {
                var previous = file.Versions.Single(value => value.Id == existing);
                if (previous.Sha256 != verified.Digest || (version is not null && !SameVersion(version, latestTarget.ObjectVersion)))
                    throw new FileOperationException(FileError.Conflict);
                return latestTarget.ToResponse(file.Id, existing);
            }

            DemandActive(file, latestBatch);
            var result = await metadata.ApplyAsync(new PublishUploadTarget(file.Id, Guid.NewGuid(), file.Revision,
                clock.GetUtcNow(), batch.Id, target.Id, blob, version), ct);
            if (result.Outcome == MetadataOutcome.Applied)
            {
                _logger.LogInformation("Published file {FileId} target {TargetId}", file.Id, target.Id);
                return target.ToResponse(file.Id, blob.Id);
            }
            if (result.Outcome != MetadataOutcome.Conflict)
                break;

            file = await metadata.FindAsync(file.Id, ct) ?? throw new FileOperationException(FileError.NotFound);
        }

        throw new FileOperationException(FileError.Conflict);
    }

    private async Task<UploadSessionRes> BuildSessionAsync(FileSnapshot file, UploadBatch batch, CancellationToken ct)
    {
        var links = new Dictionary<Guid, Uri>();
        if (!batch.Canceled && batch.ExpiresAt > clock.GetUtcNow() && file.State is FileLifecycle.Pending or FileLifecycle.Available)
        {
            foreach (var target in batch.Targets.Where(target => target.PublishedBlobId is null))
            {
                links[target.Id] = await Stage(batch).SignAsync(StageKey(file.Id, batch.Id, target.Id),
                    ObjectLinkAccess.Write, batch.ExpiresAt, target.MediaType, ct);
            }
        }

        return batch.ToResponse(file.Id, links);
    }

    private UploadBatch CreateBatch(Guid id, string fingerprint, bool direct, UploadContent? main, UploadContent? thumbnail)
    {
        var targets = ImmutableArray.CreateBuilder<UploadTargetState>(2);
        if (main is not null)
            targets.Add(CreateTarget(RepresentationSlot.Main, main));
        if (thumbnail is not null)
            targets.Add(CreateTarget(RepresentationSlot.Thumbnail, thumbnail));

        return new(id, fingerprint, clock.GetUtcNow().Add(options.SessionLifetime), direct, targets.ToImmutable(), locations.For(StorageArea.Temporary).Identity);
    }

    private void DemandActive(FileSnapshot file, UploadBatch batch)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            throw new FileOperationException(FileError.Unavailable);
        if (batch.Canceled || batch.ExpiresAt <= clock.GetUtcNow())
            throw new FileOperationException(FileError.Expired);
    }

    private void RequirePrivateLinks()
    {
        if (!locations.For(StorageArea.Temporary).SupportsPrivateLinks)
            throw new FileOperationException(FileError.PrivateLinksUnsupported);
    }

    private IObjectStorage Stage(UploadBatch batch) => batch.StagingStore is { } identity
        ? locations.Find(identity) ?? throw new FileOperationException(FileError.Unavailable)
        : storage;

    private static UploadTargetState CreateTarget(RepresentationSlot slot, UploadContent content) =>
        new(Guid.NewGuid(), slot, content.MediaType, content.DeclaredLength, content.Sha256?.ToUpperInvariant(),
            Name: content.Name, Title: content.Title);

    private static UploadBatch FindDirectBatch(FileSnapshot file, Guid sessionId) =>
        file.Uploads.FirstOrDefault(batch => batch.Id == sessionId && batch.Direct)
            ?? throw new FileOperationException(FileError.NotFound);

    private static (UploadBatch Batch, UploadTargetState Target) FindTarget(FileSnapshot file, Guid session, Guid target)
    {
        var batch = file.Uploads.FirstOrDefault(value => value.Id == session);
        var selected = batch?.Targets.FirstOrDefault(value => value.Id == target);
        if (batch is null || selected is null)
            throw new FileOperationException(FileError.NotFound);

        return (batch, selected);
    }

    private static string StageKey(Guid file, Guid session, Guid target) => $"staging/{file:N}/{session:N}/{target:N}";

    private static bool SameVersion(string? first, string? second) =>
        first is not null && second is not null && first.Trim('"') == second.Trim('"');
}