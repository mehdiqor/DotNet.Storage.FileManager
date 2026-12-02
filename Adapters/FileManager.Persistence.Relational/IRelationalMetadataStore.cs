using System.Data.Common;
using FileManager.Infrastructure.Repositories;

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