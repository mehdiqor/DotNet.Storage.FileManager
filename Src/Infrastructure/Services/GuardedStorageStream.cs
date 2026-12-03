using FilePorter.Common;
using FilePorter.Domain.Exceptions;

namespace FilePorter.Infrastructure.Services;

internal sealed class GuardedStorageStream(Stream inner) : Stream
{
    private const FileError Failure = FileError.StorageProviderFailure;

    public override bool CanRead => ProviderErrors.Run(Failure, () => inner.CanRead);
    public override bool CanSeek => ProviderErrors.Run(Failure, () => inner.CanSeek);
    public override bool CanWrite => ProviderErrors.Run(Failure, () => inner.CanWrite);
    public override bool CanTimeout => ProviderErrors.Run(Failure, () => inner.CanTimeout);
    public override long Length => ProviderErrors.Run(Failure, () => inner.Length);

    public override long Position
    {
        get => ProviderErrors.Run(Failure, () => inner.Position);
        set => ProviderErrors.Run(Failure, () => { inner.Position = value; });
    }

    public override int ReadTimeout
    {
        get => ProviderErrors.Run(Failure, () => inner.ReadTimeout);
        set => ProviderErrors.Run(Failure, () => { inner.ReadTimeout = value; });
    }

    public override int WriteTimeout
    {
        get => ProviderErrors.Run(Failure, () => inner.WriteTimeout);
        set => ProviderErrors.Run(Failure, () => { inner.WriteTimeout = value; });
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ProviderErrors.Run(Failure, () => inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer)
    {
        try
        {
            return inner.Read(buffer);
        }
        catch (Exception exception) when (ProviderErrors.ShouldWrap(exception))
        {
            throw new FilePorterProviderException(Failure, exception);
        }
    }

    public override int ReadByte() => ProviderErrors.Run(Failure, inner.ReadByte);

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        await ProviderErrors.RunAsync(Failure, () => inner.ReadAsync(buffer, offset, count, cancellationToken));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            return await inner.ReadAsync(buffer, cancellationToken);
        }
        catch (Exception exception) when (ProviderErrors.ShouldWrap(exception))
        {
            throw new FilePorterProviderException(Failure, exception);
        }
    }

    public override long Seek(long offset, SeekOrigin origin) =>
        ProviderErrors.Run(Failure, () => inner.Seek(offset, origin));

    public override void Flush() => ProviderErrors.Run(Failure, inner.Flush);

    public override async Task FlushAsync(CancellationToken cancellationToken) =>
        await ProviderErrors.RunAsync(Failure, () => inner.FlushAsync(cancellationToken));

    public override void SetLength(long value) => ProviderErrors.Run(Failure, () => inner.SetLength(value));

    public override void Write(byte[] buffer, int offset, int count) =>
        ProviderErrors.Run(Failure, () => inner.Write(buffer, offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        try
        {
            inner.Write(buffer);
        }
        catch (Exception exception) when (ProviderErrors.ShouldWrap(exception))
        {
            throw new FilePorterProviderException(Failure, exception);
        }
    }

    public override void WriteByte(byte value) => ProviderErrors.Run(Failure, () => inner.WriteByte(value));

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        await ProviderErrors.RunAsync(Failure, () => inner.WriteAsync(buffer, offset, count, cancellationToken));

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            await inner.WriteAsync(buffer, cancellationToken);
        }
        catch (Exception exception) when (ProviderErrors.ShouldWrap(exception))
        {
            throw new FilePorterProviderException(Failure, exception);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ProviderErrors.Run(Failure, inner.Dispose);

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await inner.DisposeAsync();
        }
        catch (Exception exception) when (ProviderErrors.ShouldWrap(exception))
        {
            throw new FilePorterProviderException(Failure, exception);
        }
    }
}