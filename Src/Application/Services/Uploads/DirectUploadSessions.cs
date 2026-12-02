using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Uploads;

internal sealed class DirectUploadSessions(IMetadataStore metadata,
    FileAccess access,
    UploadValidation validation,
    UploadSessionClaims claims,
    UploadStaging staging,
    UploadTargetPublisher publisher,
    TimeProvider clock,
    ILogger<DirectUploadSessions>? logger = null)
{
    private readonly ILogger<DirectUploadSessions> _logger = logger ?? NullLogger<DirectUploadSessions>.Instance;

    internal async Task<UploadSessionRes> BeginAsync(
        FileActor actor, DirectUpload request, CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);
        staging.RequirePrivateLinks();
        validation.ValidateName(request.Name, request.Title);
        var purpose = validation.GetPurpose(request.Purpose);
        validation.ValidateContent(request.Main, purpose);
        if (request.Thumbnail is { } thumbnail)
            validation.ValidateContent(thumbnail, purpose);

        var batch = claims.CreateBatch(Guid.NewGuid(), IntentHash.Compute(request), true, request.Main, request.Thumbnail);
        var file = await claims.ClaimAsync(actor, request.IdempotencyKey, request.Purpose, request.Name, request.Title,
            batch, cancellationToken);
        return await staging.DescribeAsync(file, file.Uploads[0], cancellationToken);
    }

    internal async Task<UploadSessionRes> BeginReplacementAsync(FileActor actor, Guid fileId, ReplaceUpload request,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        staging.RequirePrivateLinks();
        if (request.SessionId == Guid.Empty || (request.Main is null && request.Thumbnail is null))
            throw new FileOperationException(FileError.InvalidUpload);

        var purpose = validation.GetPurpose(file.Upload.Purpose);
        if (request.Main is { } main)
            validation.ValidateContent(main, purpose);
        if (request.Thumbnail is { } thumbnail)
            validation.ValidateContent(thumbnail, purpose);

        var fingerprint = IntentHash.Compute(request);
        var batch = claims.CreateBatch(request.SessionId, fingerprint, true, request.Main, request.Thumbnail);
        var replacement = await claims.ClaimReplacementAsync(actor, file, batch, cancellationToken);
        return await staging.DescribeAsync(replacement.File, replacement.Batch, cancellationToken);
    }

    internal async Task<UploadSessionRes> GetSessionAsync(FileActor actor, Guid fileId, Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        var batch = FindDirectBatch(file, sessionId);
        return await staging.DescribeAsync(file, batch, cancellationToken);
    }

    internal async Task CancelSessionAsync(FileActor actor, Guid fileId, Guid sessionId,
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

    internal async Task<UploadCompletionRes> CompleteAsync(FileActor actor, Guid fileId, Guid sessionId, Guid targetId,
        string? expectedVersion = null, CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.CompleteUpload, cancellationToken);
        return await publisher.CompleteTargetAsync(file, sessionId, targetId, expectedVersion, cancellationToken);
    }

    internal async Task<UploadCompletionRes> AcceptNotificationAsync(FileActor actor, UploadNotice notice,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, notice.FileId, FilePermission.NotifyUpload, cancellationToken);
        var (batch, _) = UploadStaging.FindTarget(file, notice.SessionId, notice.TargetId);
        if (notice.Store != staging.Resolve(batch).Identity || string.IsNullOrWhiteSpace(notice.Version) ||
            notice.Key != UploadStaging.Key(notice.FileId, notice.SessionId, notice.TargetId))
            throw new FileOperationException(FileError.InvalidUpload);

        return await publisher.CompleteTargetAsync(file, notice.SessionId, notice.TargetId, notice.Version, cancellationToken);
    }

    private static UploadBatch FindDirectBatch(FileSnapshot file, Guid sessionId) =>
        file.Uploads.FirstOrDefault(batch => batch.Id == sessionId && batch.Direct)
            ?? throw new FileOperationException(FileError.NotFound);
}