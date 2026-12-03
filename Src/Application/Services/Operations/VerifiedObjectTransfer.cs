using System.Buffers;
using System.Security.Cryptography;
using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces;
using FilePorter.Application.Services.Uploads;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;

namespace FilePorter.Application.Services.Operations;

internal sealed class VerifiedObjectTransfer(UploadSpool spool)
{
    internal async Task<VerifiedUpload> ReadAsync(
        IObjectStorage storage,
        Representation blob,
        long maximum,
        CancellationToken ct)
    {
        var stored = await storage.StatVerifiedAsync(blob, ct);

        await using var opened = await storage.OpenAsync(blob.Key, expected: stored, cancellationToken: ct);
        return await spool.VerifyAsync(
            opened.Content,
            new UploadContent(
                "application/octet-stream",
                blob.Object.Length,
                blob.Sha256),
            new UploadPurpose(maximum, new HashSet<string> { "application/octet-stream" }),
            ct);
    }

    internal async Task<StoredObject> WriteAsync(
        IObjectStorage storage,
        string key,
        string type,
        VerifiedUpload bytes,
        CancellationToken ct)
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
                actual.Split(';', 2)[0].Trim(),
                type,
                StringComparison.OrdinalIgnoreCase)))
            throw new FileOperationException(FileError.LengthMismatch);

        await using var saved = await storage.OpenAsync(key, expected: stored, cancellationToken: ct);
        var digest = await HashExactAsync(saved.Content, bytes.Length, ct);
        if (Convert.ToHexString(digest) != bytes.Digest)
            throw new FileOperationException(FileError.DigestMismatch);

        return stored;
    }

    private static async Task<byte[]> HashExactAsync(Stream input, long length, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var remaining = length;
            while (remaining > 0)
            {
                var count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), ct);
                if (count == 0)
                    throw new FileOperationException(FileError.LengthMismatch);

                hash.AppendData(buffer.AsSpan(0, count));
                remaining -= count;
            }

            if (await input.ReadAsync(buffer.AsMemory(0, 1), ct) != 0)
                throw new FileOperationException(FileError.LengthMismatch);

            return hash.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}