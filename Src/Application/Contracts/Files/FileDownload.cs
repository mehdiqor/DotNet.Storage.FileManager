using FileManager.Application.Contracts;

namespace FileManager.Application.Contracts.Files;

/// <summary>Owns the storage response. Dispose after reading or forwarding the content.</summary>
public sealed class FileDownload : IAsyncDisposable
{
    private readonly StorageRead _read;

    internal FileDownload(StorageRead read, string name, string mediaType, long totalLength, ObjectRange? range)
    {
        _read = read;
        Content = read.Content;
        Name = name;
        MediaType = mediaType;
        TotalLength = totalLength;
        Range = range;
    }

    public Stream Content { get; }
    public string Name { get; }
    public string MediaType { get; }
    public long TotalLength { get; }
    public ObjectRange? Range { get; }
    public long ContentLength => Range?.Length ?? TotalLength;

    public async ValueTask DisposeAsync() => await _read.DisposeAsync();
}