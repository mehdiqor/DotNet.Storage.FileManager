using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Contracts;
using FilePorter.Application.Validators;
using FilePorter.Common;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using FilePorter.Infrastructure.Repositories;
using FilePorter.Infrastructure.Services;

namespace FilePorter.Application.Services;

internal sealed class StreamUploads(
    UploadValidation validation,
    UploadSpool spool,
    SessionCatalog sessions,
    UploadFinalizer finalizer,
    GuardedMetadataStore metadata)
{
    internal async Task<IReadOnlyList<UploadCompletionRes>> UploadAsync(
        FileActor actor,
        CatalogFile? file,
        string retryKey,
        string purpose,
        string name,
        string? title,
        StreamUploadPart? main,
        StreamUploadPart? thumbnail,
        CancellationToken ct)
    {
        validation.ValidateIntent(retryKey, name, title, main?.Upload, thumbnail?.Upload, purpose);
        var policy = validation.GetPurpose(purpose);

        await using var mainBytes = await VerifyAsync(main, policy, ct);
        await using var thumbnailBytes = await VerifyAsync(thumbnail, policy, ct);
        var mainDescription = Describe(main, mainBytes);
        var thumbnailDescription = Describe(thumbnail, thumbnailBytes);

        var fingerprint = IntentHash.Compute(new
        {
            purpose,
            name,
            title,
            Main = mainDescription,
            Thumbnail = thumbnailDescription,
            MainDeclaration = main?.Upload,
            ThumbnailDeclaration = thumbnail?.Upload,
            Direct = false
        });

        var session = await sessions.BeginAsync(
            actor,
            file,
            retryKey,
            purpose,
            name,
            title,
            fingerprint,
            false,
            mainDescription,
            thumbnailDescription,
            ct);

        var results = new List<UploadCompletionRes>(2);
        foreach (var target in session.Targets())
        {
            var currentFile = await metadata.FindFileAsync(session.FileId, ct)
                ?? throw new FileOperationException(FileError.NotFound);
            var currentSession = await metadata.FindSessionAsync(session.Id, ct)
                ?? throw new FileOperationException(FileError.Expired);
            var bytes = target.Slot == RepresentationSlot.Main ? mainBytes : thumbnailBytes;
            results.Add(await finalizer.PublishAsync(currentFile, currentSession, target.Id, bytes, null, ct));
        }

        return results;
    }

    private async Task<VerifiedUpload?> VerifyAsync(
        StreamUploadPart? part,
        UploadPurpose policy,
        CancellationToken ct) =>
        part is null ? null : await spool.VerifyAsync(part.Content, part.Upload, policy, ct);

    private static UploadContent? Describe(StreamUploadPart? part, VerifiedUpload? verified) =>
        part is not null && verified is not null
            ? part.Upload with { DeclaredLength = verified.Length, Sha256 = verified.Digest }
            : null;
}