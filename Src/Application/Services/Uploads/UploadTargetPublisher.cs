using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Uploads;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Uploads;

internal sealed class UploadTargetPublisher(IMetadataStore metadata,
    UploadStaging staging,
    UploadValidation validation,
    UploadSpool spool,
    BlobPublisher publisher,
    TimeProvider clock,
    ILogger<UploadTargetPublisher>? logger = null)
{
    private readonly ILogger<UploadTargetPublisher> _logger = logger ?? NullLogger<UploadTargetPublisher>.Instance;

    internal async Task<UploadCompletionRes> CompleteTargetAsync(FileSnapshot file, Guid sessionId, Guid targetId,
        string? expectedVersion, CancellationToken ct)
    {
        var (batch, target) = UploadStaging.FindTarget(file, sessionId, targetId);
        if (target.PublishedBlobId is { } blob)
        {
            if (expectedVersion is not null && !UploadStaging.SameVersion(expectedVersion, target.ObjectVersion))
                throw new FileOperationException(FileError.Conflict);
            return target.ToResponse(file.Id, blob);
        }

        staging.DemandActive(file, batch);
        var key = UploadStaging.Key(file.Id, sessionId, targetId);
        var bucket = staging.Resolve(batch);
        var staged = await bucket.StatAsync(key, ct) ?? throw new FileOperationException(FileError.Unavailable);
        if (expectedVersion is not null &&
            !UploadStaging.SameVersion(expectedVersion, staged.VersionId) && !UploadStaging.SameVersion(expectedVersion, staged.ETag))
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

    internal async Task<UploadCompletionRes> PublishAsync(FileSnapshot file, UploadBatch batch, UploadTargetState target,
        VerifiedUpload verified, UploadPurpose purpose, string? version, CancellationToken ct)
    {
        _logger.LogInformation("Publishing file {FileId} target {TargetId}", file.Id, target.Id);
        var blob = await publisher.PublishAsync(file, target, verified, purpose.ReuseVerifiedContent, ct);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (latestBatch, latestTarget) = UploadStaging.FindTarget(file, batch.Id, target.Id);
            if (latestTarget.PublishedBlobId is { } existing)
            {
                var previous = file.Versions.Single(value => value.Id == existing);
                if (previous.Sha256 != verified.Digest || (version is not null && !UploadStaging.SameVersion(version, latestTarget.ObjectVersion)))
                    throw new FileOperationException(FileError.Conflict);
                return latestTarget.ToResponse(file.Id, existing);
            }

            staging.DemandActive(file, latestBatch);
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
}