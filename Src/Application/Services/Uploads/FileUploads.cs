using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces.Uploads;

namespace FileManager.Application.Services.Uploads;

internal sealed class FileUploads(
    StreamUploads streams,
    DirectUploadSessions sessions,
    FileMetadataEditor editor,
    UploadReconciliation reconciliation) : IFileUploads
{
    public async Task<UploadCompletionRes> UploadAsync(
        FileActor actor, StreamUpload request, CancellationToken cancellationToken = default)
    {
        var result = await UploadRepresentationsAsync(actor, request, cancellationToken);
        return result[0];
    }

    public async Task<IReadOnlyList<UploadCompletionRes>> UploadRepresentationsAsync(
        FileActor actor, StreamUpload request, CancellationToken cancellationToken = default) =>
        await streams.UploadRepresentationsAsync(actor, request, cancellationToken);

    public async Task<IReadOnlyList<UploadCompletionRes>> ReplaceStreamsAsync(
        FileActor actor, Guid fileId, StreamReplacement request, CancellationToken cancellationToken = default) =>
        await streams.ReplaceStreamsAsync(actor, fileId, request, cancellationToken);

    public async Task<UploadSessionRes> BeginAsync(
        FileActor actor, DirectUpload request, CancellationToken cancellationToken = default) =>
        await sessions.BeginAsync(actor, request, cancellationToken);

    public async Task<UploadSessionRes> BeginReplacementAsync(
        FileActor actor, Guid fileId, ReplaceUpload request, CancellationToken cancellationToken = default) =>
        await sessions.BeginReplacementAsync(actor, fileId, request, cancellationToken);

    public async Task<UploadSessionRes> GetSessionAsync(
        FileActor actor, Guid fileId, Guid sessionId, CancellationToken cancellationToken = default) =>
        await sessions.GetSessionAsync(actor, fileId, sessionId, cancellationToken);

    public async Task CancelSessionAsync(
        FileActor actor, Guid fileId, Guid sessionId, CancellationToken cancellationToken = default) =>
        await sessions.CancelSessionAsync(actor, fileId, sessionId, cancellationToken);

    public async Task<UploadCompletionRes> CompleteAsync(
        FileActor actor, Guid fileId, Guid sessionId, Guid targetId, string? expectedVersion = null,
        CancellationToken cancellationToken = default) =>
        await sessions.CompleteAsync(actor, fileId, sessionId, targetId, expectedVersion, cancellationToken);

    public async Task<UploadCompletionRes> AcceptNotificationAsync(
        FileActor actor, UploadNotice notice, CancellationToken cancellationToken = default) =>
        await sessions.AcceptNotificationAsync(actor, notice, cancellationToken);

    public async Task EditAsync(
        FileActor actor, Guid fileId, FileMetadataEdit request, CancellationToken cancellationToken = default) =>
        await editor.EditAsync(actor, fileId, request, cancellationToken);

    public async Task<UploadReconciliationResult> ReconcileAsync(
        FileActor actor, Guid? after = null, int limit = 100, CancellationToken cancellationToken = default) =>
        await reconciliation.ReconcileAsync(actor, after, limit, cancellationToken);
}