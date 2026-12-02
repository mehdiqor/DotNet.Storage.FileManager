using FileManager.Application.Contracts;
using FileManager.Application.Services.Operations;

namespace FileManager.Application.Services.Files;

/// <summary>Owns the storage response. Dispose after reading or forwarding the content.</summary>
public sealed class FileDownload : IAsyncDisposable
{
    private readonly StorageRead _read;

    internal FileDownload(StorageRead read, string name, string mediaType, long totalLength, ObjectRange? range)
    {
        _read = read;
        Content = new MeteredReadStream(read.Content);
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