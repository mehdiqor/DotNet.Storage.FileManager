using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Framework.Extensions.Uploads;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Uploads;

internal sealed class StreamUploads(IMetadataStore metadata,
    FileAccess access,
    UploadValidation validation,
    UploadSpool spool,
    UploadSessionClaims claims,
    UploadStaging staging,
    UploadTargetPublisher publisher)
{
    internal async Task<IReadOnlyList<UploadCompletionRes>> UploadRepresentationsAsync(
        FileActor actor, StreamUpload request, CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Upload, actor.OwnerScope, null, request.Purpose, cancellationToken);
        validation.ValidateName(request.Name, request.Title);
        var purpose = validation.GetPurpose(request.Purpose);

        await using var main = await VerifyAsync(new StreamUploadPart(request.Content, request.Upload), purpose, cancellationToken);
        await using var thumbnail = await VerifyAsync(request.Thumbnail, purpose, cancellationToken);
        var expected = Describe(request.Upload, main);
        var preview = Describe(request.Thumbnail?.Upload, thumbnail);
        var fingerprint = preview is null
            ? IntentHash.Compute(new { request.Purpose, request.Name, request.Title, Content = expected, Direct = false })
            : IntentHash.Compute(new { request.Purpose, request.Name, request.Title, Content = expected, Thumbnail = preview, Direct = false });

        var batch = claims.CreateBatch(Guid.NewGuid(), fingerprint, false, expected, preview);
        var file = await claims.ClaimAsync(actor, request.IdempotencyKey, request.Purpose, request.Name,
            request.Title, batch, cancellationToken);

        return await PublishStreamsAsync(file, file.Uploads[0], main, thumbnail, purpose, cancellationToken);
    }

    internal async Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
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
        var batch = claims.CreateBatch(request.SessionId, fingerprint, false, expected, preview);
        var replacement = await claims.ClaimReplacementAsync(actor, file, batch, cancellationToken);

        return await PublishStreamsAsync(replacement.File, replacement.Batch, main, thumbnail, purpose, cancellationToken);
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

            staging.DemandActive(file, batch);
            var content = (target.Slot == RepresentationSlot.Main ? main : thumbnail)
                ?? throw new FileOperationException(FileError.InvalidUpload);
            await staging.Resolve(batch).PutAsync(UploadStaging.Key(file.Id, batch.Id, target.Id), content.Stream, content.Length,
                target.MediaType, ct);
            results.Add(await publisher.PublishAsync(file, batch, target, content, purpose, null, ct));
        }

        return results;
    }
}