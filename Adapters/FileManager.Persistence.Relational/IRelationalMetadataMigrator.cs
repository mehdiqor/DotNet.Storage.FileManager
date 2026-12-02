namespace FileManager.Persistence.Relational;

/// <summary>Schema management performed explicitly by the host during deployment.</summary>
public interface IRelationalMetadataMigrator
{
    /// <summary>
    /// Applies forward migrations up to the requested version, or the latest version when omitted.
    /// Only one process should migrate the catalog at a time.
    /// </summary>
    Task MigrateAsync(int? targetVersion = null, CancellationToken cancellationToken = default);
}