namespace FileManager.Application.Contracts;

/// <summary>Owns both the content stream and the underlying provider response.</summary>
public sealed class StorageRead(Stream content, IDisposable? response = null) : IAsyncDisposable
{
    public Stream Content { get; } = content;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Content.DisposeAsync();
        }
        finally
        {
            response?.Dispose();
        }
    }
}