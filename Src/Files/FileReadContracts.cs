using FileManager.Operations;
using FileManager.Application.DTOs;
using FileManager.Persistence;

namespace FileManager.Files;

public sealed record FileMiniRes(Guid Id, string Url, string Name);

public sealed record FileRes(Guid Id, string Name, string? Title, string Purpose, FileLifecycle Status,
    DateTimeOffset CreatedAt, long Revision, string? MediaType, long? Length, FileMiniRes? Content, FileMiniRes? Thumbnail,
    ScanVerdict Scan = ScanVerdict.Disabled, ScanReason? ScanReason = null, ScanVerdict? ThumbnailScan = null);

public sealed record FileQuery(Guid? After = null, int Limit = 100, FileLifecycle? Status = null,
    HostReference? LinkedTo = null, FileEntity? Entity = null);

public sealed record FilePage(IReadOnlyList<FileRes> Files, Guid? Cursor);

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

public interface IFileReader
{
    Task<FileRes> GetAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FileRes>> GetManyAsync(FileActor actor, IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default);
    Task<FilePage> ListAsync(FileActor actor, FileQuery query, CancellationToken cancellationToken = default);
    Task<FileRes?> FindByKeyAsync(FileActor actor, string key, CancellationToken cancellationToken = default);
    Task<FileRes?> FindBySha256Async(FileActor actor, string digest, CancellationToken cancellationToken = default);

    /// <summary>Opens a full or single-range streaming read. A multi-range or If-Range request uses the full body.</summary>
    Task<FileDownload> OpenAsync(FileActor actor, Guid fileId, RepresentationSlot slot = RepresentationSlot.Main,
        string? range = null, string? ifRange = null, CancellationToken cancellationToken = default);

    Task<Uri> GetLinkAsync(FileActor actor, Guid fileId, TimeSpan lifetime,
        RepresentationSlot slot = RepresentationSlot.Main, CancellationToken cancellationToken = default);
}