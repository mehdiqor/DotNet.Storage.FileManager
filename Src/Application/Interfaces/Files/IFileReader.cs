using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Services.Files;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Files;

public interface IFileReader
{
    Task<FileRes> GetAsync(
        FileActor actor,
        Guid fileId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        FileActor actor,
        Guid fileId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileRes>> GetManyAsync(
        FileActor actor,
        IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default);

    Task<FilePage> ListAsync(
        FileActor actor,
        FileQuery query,
        CancellationToken cancellationToken = default);

    Task<FileRes?> FindByKeyAsync(
        FileActor actor,
        string key,
        CancellationToken cancellationToken = default);

    Task<FileRes?> FindBySha256Async(
        FileActor actor,
        string digest,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a full or single-range streaming read. A multi-range or If-Range request uses the full body.</summary>
    Task<FileDownload> OpenAsync(
        FileActor actor,
        Guid fileId,
        RepresentationSlot slot = RepresentationSlot.Main,
        string? range = null,
        string? ifRange = null,
        CancellationToken cancellationToken = default);

    Task<Uri> GetLinkAsync(
        FileActor actor,
        Guid fileId,
        TimeSpan lifetime,
        RepresentationSlot slot = RepresentationSlot.Main,
        CancellationToken cancellationToken = default);
}