using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Files;

public interface IFileMaintenance
{
    Task<FileDeletionResult> DeleteAsync(
        FileActor actor,
        Guid fileId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileDeletionResult>> DeleteManyAsync(
        FileActor actor,
        IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default);

    /// <summary>Detaches an entity and schedules unreferenced files within the caller's transaction.</summary>
    Task<IReadOnlyList<FileDeletionResult>> DeleteByEntityAsync(
        IMetadataStore transaction,
        FileActor actor,
        FileEntity entity,
        CancellationToken cancellationToken = default);

    Task<FileMaintenancePage> RemoveScopeAsync(
        FileActor actor,
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task TransferAsync(
        FileActor actor,
        Guid fileId,
        string destinationScope,
        CancellationToken cancellationToken = default);

    Task<FileTransferPage> TransferScopeAsync(
        FileActor actor,
        string destinationScope,
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<FileCleanupResult> CleanupAsync(
        FileActor actor,
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);
}