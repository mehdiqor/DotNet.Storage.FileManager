using System.Buffers;
using System.Security.Cryptography;
using FileManager.Domain.Exceptions;

namespace FileManager.Uploads;

internal sealed class UploadSpool(FileUploadOptions options)
{
    private long _reserved;

    internal async Task<VerifiedUpload> VerifyAsync(
        Stream source, UploadContent expected, UploadPurpose purpose, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(options.SpoolDirectory);
        var path = Path.Combine(options.SpoolDirectory, $"filemanager-{Guid.NewGuid():N}.tmp");
        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = System.IO.FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan,
            BufferSize = 4096
        };
        if (!OperatingSystem.IsWindows())
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        var destination = new FileStream(path, streamOptions);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var prefix = new byte[4096];
        var prefixLength = 0;
        var length = 0L;

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            while (true)
            {
                var count = await source.ReadAsync(buffer.AsMemory(0, 64 * 1024), ct);
                if (count == 0)
                    break;

                if (count > purpose.MaximumBytes - length)
                    throw new FileOperationException(FileError.TooLarge);
                if (expected.DeclaredLength is { } declared && count > declared - length)
                    throw new FileOperationException(FileError.LengthMismatch);

                Reserve(count);
                length += count;

                var signatureBytes = Math.Min(prefix.Length - prefixLength, count);
                buffer.AsSpan(0, signatureBytes).CopyTo(prefix.AsSpan(prefixLength));
                prefixLength += signatureBytes;
                hash.AppendData(buffer.AsSpan(0, count));
                await destination.WriteAsync(buffer.AsMemory(0, count), ct);
            }

            var digest = Convert.ToHexString(hash.GetHashAndReset());
            if (length == 0)
                throw new FileOperationException(FileError.InvalidUpload);
            if (expected.DeclaredLength is { } size && size != length)
                throw new FileOperationException(FileError.LengthMismatch);
            if (expected.Sha256 is { } declaredHash && !digest.Equals(declaredHash, StringComparison.OrdinalIgnoreCase))
                throw new FileOperationException(FileError.DigestMismatch);
            var header = prefix.AsMemory(0, prefixLength);
            var validFormat = options.CustomSignatures.TryGetValue(expected.MediaType, out var custom)
                ? custom(header)
                : MediaFormatCatalog.Matches(expected.MediaType, header.Span);
            if (!validFormat)
                throw new FileOperationException(FileError.SignatureMismatch);

            await destination.FlushAsync(ct);
            destination.Position = 0;
            return new VerifiedUpload(destination, length, digest, Release);
        }
        catch
        {
            try
            {
                await destination.DisposeAsync();
            }
            finally
            {
                Release(length);
            }

            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private void Reserve(int bytes)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref _reserved);
            if (bytes > options.SpoolQuotaBytes - current)
                throw new FileOperationException(FileError.TooLarge);
        }
        while (Interlocked.CompareExchange(ref _reserved, current + bytes, current) != current);
    }

    private void Release(long length) => Interlocked.Add(ref _reserved, -length);
}

internal sealed class VerifiedUpload(FileStream stream, long length, string digest, Action<long> release)
    : IAsyncDisposable
{
    private int _disposed;
    internal FileStream Stream => stream;
    internal long Length => length;
    internal string Digest => digest;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            await stream.DisposeAsync();
        }
        finally
        {
            release(length);
        }
    }
}