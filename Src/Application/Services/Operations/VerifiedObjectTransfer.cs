using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Services.Uploads;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class VerifiedObjectTransfer(UploadSpool spool)
{
    internal async Task<VerifiedUpload> ReadAsync(IObjectStorage storage, BlobVersion blob, long maximum, CancellationToken ct)
    {
        var stored = await storage.StatAsync(blob.Key, ct, blob.VersionId);
        if (stored is null || stored.Length != blob.Length || (blob.ETag is { } etag && etag != stored.ETag))
            throw new FileOperationException(FileError.Unavailable);

        await using var opened = await storage.OpenAsync(blob.Key, expected: stored, cancellationToken: ct);
        return await spool.VerifyAsync(opened.Content, new UploadContent("application/octet-stream", blob.Length, blob.Sha256),
            new UploadPurpose(maximum, new HashSet<string> { "application/octet-stream" }), ct);
    }

    internal async Task<StoredObject> WriteAsync(IObjectStorage storage, string key, string type,
        VerifiedUpload bytes, CancellationToken ct)
    {
        var stored = await storage.StatAsync(key, ct);
        if (stored is null)
        {
            bytes.Stream.Position = 0;
            await storage.PutAsync(key, bytes.Stream, bytes.Length, type, ct);
            stored = await storage.StatAsync(key, ct);
        }

        if (stored is null || stored.Length != bytes.Length ||
            (stored.MediaType is { Length: > 0 } actual && !string.Equals(
                actual.Split(';', 2)[0].Trim(), type, StringComparison.OrdinalIgnoreCase)))
            throw new FileOperationException(FileError.LengthMismatch);

        await using var saved = await storage.OpenAsync(key, expected: stored, cancellationToken: ct);
        var digest = await System.Security.Cryptography.SHA256.HashDataAsync(saved.Content, ct);
        if (Convert.ToHexString(digest) != bytes.Digest)
            throw new FileOperationException(FileError.DigestMismatch);

        return stored;
    }

    internal static Guid StableId(string value)
    {
        var digest = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return new Guid(digest.AsSpan(0, 16));
    }
}