namespace FileManager.Application.Services.Uploads;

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