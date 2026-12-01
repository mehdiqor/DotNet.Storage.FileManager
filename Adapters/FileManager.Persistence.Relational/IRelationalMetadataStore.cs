using System.Data.Common;

namespace FileManager.Persistence.Relational;

/// <summary>Metadata store with explicit, host-owned native transactions.</summary>
public interface IRelationalMetadataStore : IMetadataStore
{
    /// <summary>
    /// Returns an instance bound to the active transaction on the exact connection supplied in DI.
    /// The caller owns its connection and transaction. Await all operations before commit or rollback.
    /// </summary>
    IMetadataStore Enlist(DbTransaction transaction);
}

/// <summary>Schema management performed explicitly by the host during deployment.</summary>
public interface IRelationalMetadataMigrator
{
    /// <summary>
    /// Applies forward migrations up to the requested version, or the latest version when omitted.
    /// Only one process should migrate the catalog at a time.
    /// </summary>
    Task MigrateAsync(int? targetVersion = null, CancellationToken cancellationToken = default);
}

/// <summary>The whole database unit of work may be retried after contention or serialization failure.</summary>
public sealed class MetadataRetryException : Exception
{
    internal MetadataRetryException(Exception innerException)
        : base("The metadata transaction encountered contention. Retry the complete database unit of work.",
            innerException)
    {
    }
}