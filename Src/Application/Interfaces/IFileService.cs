using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Files;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Domain.Enums;

namespace FilePorter.Application.Interfaces;

/// <summary>Manages scoped logical files. Hosts own their business references and input streams.</summary>
public interface IFileService
{
    /// <summary>Uploads main and optional thumbnail bytes. Each target has its own committed result.</summary>
    Task<UploadCompletionRes> UploadAsync(
        FileActor actor,
        StreamUpload request,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
        FileActor actor,
        Guid fileId,
        StreamReplacement request,
        CancellationToken cancellationToken = default);
    Task<UploadSessionRes> BeginAsync(
        FileActor actor,
        DirectUpload request,
        CancellationToken cancellationToken = default);
    Task<UploadSessionRes> BeginReplacementAsync(
        FileActor actor,
        Guid fileId,
        ReplaceUpload request,
        CancellationToken cancellationToken = default);
    Task<UploadSessionRes> GetSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken = default);
    Task CancelSessionAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        CancellationToken cancellationToken = default);
    Task<UploadCompletionRes> CompleteAsync(
        FileActor actor,
        Guid fileId,
        Guid sessionId,
        Guid targetId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default);

    Task<FileRes> GetAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
    Task<FilePage> ListAsync(
        FileActor actor,
        int limit = 100,
        Guid? after = null,
        CancellationToken cancellationToken = default);
    Task<FileDownload> OpenAsync(
        FileActor actor,
        Guid fileId,
        RepresentationSlot slot = RepresentationSlot.Main,
        ObjectRange? range = null,
        CancellationToken cancellationToken = default);
    Task<Uri> GetLinkAsync(
        FileActor actor,
        Guid fileId,
        TimeSpan lifetime,
        RepresentationSlot slot = RepresentationSlot.Main,
        CancellationToken cancellationToken = default);

    /// <summary>Requests deletion after the host has checked its retained business references.</summary>
    Task DeleteAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
    Task<int> CleanupAsync(FileActor actor, int limit = 100, CancellationToken cancellationToken = default);
}