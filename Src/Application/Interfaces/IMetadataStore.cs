using FilePorter.Domain.Entities;

namespace FilePorter.Application.Interfaces;

/// <summary>Compact catalog extension point. Reads return detached snapshots.</summary>
public interface IMetadataStore
{
    Task InitializeAsync(
        CancellationToken cancellationToken = default);

    Task<CatalogFile?> FindFileAsync(
        Guid id,
        CancellationToken cancellationToken);

    Task<UploadSession?> FindSessionAsync(
        Guid id,
        CancellationToken cancellationToken);

    Task<UploadSession?> FindUploadAsync(
        string identity,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogFile>> ListAsync(
        string scope,
        Guid? after,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogFile>> DueScansAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogFile>> DueDeletionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<UploadSession>> DueSessionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically compare and write the supplied records. A null original means insert, a null replacement means delete.
    /// Each updated record advances exactly one revision. Conflicts return false and leave both records unchanged.
    /// </summary>
    Task<bool> CommitAsync(
        CatalogFile? originalFile,
        CatalogFile? file,
        UploadSession? originalSession,
        UploadSession? session,
        CancellationToken cancellationToken);
}