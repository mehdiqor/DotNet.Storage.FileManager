using System.Collections.Immutable;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Services.Operations;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Uploads;

internal sealed class UploadSessionClaims(IMetadataStore metadata,
    FileAccess access,
    StorageLocations locations,
    FileUploadOptions options,
    TimeProvider clock,
    ILogger<UploadSessionClaims>? logger = null)
{
    private readonly ILogger<UploadSessionClaims> _logger = logger ?? NullLogger<UploadSessionClaims>.Instance;

    internal async Task<FileSnapshot> ClaimAsync(FileActor actor, string key, string purpose, string name,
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

    internal async Task<(FileSnapshot File, UploadBatch Batch)> ClaimReplacementAsync(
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

    internal UploadBatch CreateBatch(Guid id, string fingerprint, bool direct, UploadContent? main, UploadContent? thumbnail)
    {
        var targets = ImmutableArray.CreateBuilder<UploadTargetState>(2);
        if (main is not null)
            targets.Add(CreateTarget(RepresentationSlot.Main, main));
        if (thumbnail is not null)
            targets.Add(CreateTarget(RepresentationSlot.Thumbnail, thumbnail));

        return new UploadBatch(id, fingerprint, clock.GetUtcNow().Add(options.SessionLifetime), direct, targets.ToImmutable(), locations.For(StorageArea.Temporary).Identity);
    }

    private static UploadTargetState CreateTarget(RepresentationSlot slot, UploadContent content) =>
        new(Guid.NewGuid(), slot, content.MediaType, content.DeclaredLength, content.Sha256?.ToUpperInvariant(),
            Name: content.Name, Title: content.Title);
}