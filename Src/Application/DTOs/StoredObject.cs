namespace FileManager.Application.DTOs;

public sealed record StoredObject(long Length, string? ETag, string? VersionId = null, string? MediaType = null);

public sealed record ObjectEntry(string Key, long Length);

public enum ObjectLinkAccess { Read, Write }

public readonly record struct ObjectRange(long Start, long End)
{
    public long Length => checked(End - Start + 1);
}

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