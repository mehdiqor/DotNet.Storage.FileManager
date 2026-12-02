using FileManager.Application.Contracts;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Files;

/// <summary>Stages host references inside a metadata store explicitly enlisted in the caller's native transaction.</summary>
/// <remarks>Any exception requires rollback of the complete host unit of work.</remarks>
public interface IFileReferences
{
    Task AttachAsync(
        IMetadataStore transaction,
        FileActor actor,
        Guid fileId,
        HostReference reference,
        CancellationToken cancellationToken = default);

    Task DetachAsync(
        IMetadataStore transaction,
        FileActor actor,
        Guid fileId,
        HostReference reference,
        CancellationToken cancellationToken = default);

    Task ReplaceAsync(
        IMetadataStore transaction,
        FileActor actor,
        HostReference reference,
        IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken = default);

    /// <summary>Optionally schedules detached files for deletion when they have no other host references.</summary>
    Task ReplaceAsync(
        IMetadataStore transaction,
        FileActor actor,
        HostReference reference,
        IReadOnlyCollection<Guid> fileIds,
        bool scheduleDetachedDeletion,
        CancellationToken cancellationToken = default);
}