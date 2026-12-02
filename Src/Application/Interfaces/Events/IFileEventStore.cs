using FileManager.Application.Contracts.Events;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Events;

/// <summary>Adapter port. Every read uses committed state and each checkpoint write compares its revision.</summary>
public interface IFileEventStore
{
    Task<MetadataEvent?> NextAsync(
        Guid fileId,
        long after,
        CancellationToken cancellationToken);

    Task<EventCheckpoint> GetAsync(
        Guid fileId,
        string subscriber,
        CancellationToken cancellationToken);

    Task<bool> CompareExchangeAsync(
        Guid fileId,
        string subscriber,
        EventCheckpoint expected,
        EventCheckpoint next,
        CancellationToken cancellationToken);

    Task PruneAsync(
        Guid fileId,
        long through,
        DateTimeOffset before,
        CancellationToken cancellationToken);
}