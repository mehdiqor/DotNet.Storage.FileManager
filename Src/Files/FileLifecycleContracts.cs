using FileManager.Persistence;

namespace FileManager.Files;

public sealed record FileEntity(string Kind, string RecordId);

public sealed class FileLifecycleOptions
{
    public TimeSpan CleanupGracePeriod { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan CleanupLease { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MaximumDownloadLinkLifetime { get; set; } = TimeSpan.FromMinutes(15);
}

public enum DeletionOutcome { Scheduled, RetainedByReference, Missing, Contended }

public sealed record FileDeletionResult(Guid FileId, DeletionOutcome Outcome);
public sealed record FileMaintenancePage(IReadOnlyList<FileDeletionResult> Files, Guid? Cursor);
public sealed record FileCleanupResult(int Deleted, Guid? Cursor);
public enum TransferOutcome { Transferred, RetainedByReference, Contended }
public sealed record FileTransferResult(Guid FileId, TransferOutcome Outcome);
public sealed record FileTransferPage(IReadOnlyList<FileTransferResult> Files, Guid? Cursor);

/// <summary>Stages host references inside a metadata store explicitly enlisted in the caller's native transaction.</summary>
/// <remarks>Any exception requires rollback of the complete host unit of work.</remarks>
public interface IFileReferences
{
    Task AttachAsync(IMetadataStore transaction, FileActor actor, Guid fileId, HostReference reference,
        CancellationToken cancellationToken = default);
    Task DetachAsync(IMetadataStore transaction, FileActor actor, Guid fileId, HostReference reference,
        CancellationToken cancellationToken = default);
    Task ReplaceAsync(IMetadataStore transaction, FileActor actor, HostReference reference,
        IReadOnlyCollection<Guid> fileIds, CancellationToken cancellationToken = default);
}

public interface IFileMaintenance
{
    Task<FileDeletionResult> DeleteAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FileDeletionResult>> DeleteManyAsync(FileActor actor, IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default);

    /// <summary>Detaches an entity and schedules unreferenced files within the caller's transaction.</summary>
    Task<IReadOnlyList<FileDeletionResult>> DeleteByEntityAsync(IMetadataStore transaction, FileActor actor,
        FileEntity entity, CancellationToken cancellationToken = default);

    Task<FileMaintenancePage> RemoveScopeAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default);
    Task TransferAsync(FileActor actor, Guid fileId, string destinationScope, CancellationToken cancellationToken = default);
    Task<FileTransferPage> TransferScopeAsync(FileActor actor, string destinationScope, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default);
    Task<FileCleanupResult> CleanupAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default);
}