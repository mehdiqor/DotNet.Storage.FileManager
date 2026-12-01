namespace FileManager.Persistence;

/// <summary>Advertised metadata features for a configured store.</summary>
[Flags]
public enum MetadataCapabilities
{
    None = 0,
    HostTransactions = 1,
    EventCapture = 2
}

/// <summary>Outcome of an atomic command.</summary>
public enum MetadataOutcome { Applied, Replayed, Conflict, Missing, Blocked }

/// <summary>Outcome and the revision relevant to that command.</summary>
public sealed record MetadataResult(MetadataOutcome Outcome, Guid FileId, long? Revision = null);

/// <summary>Provider-neutral metadata persistence. All timestamps must use UTC.</summary>
/// <remarks>
/// Await operations sequentially on each scoped instance. Use independent scopes for competing
/// operations. A canceled or interrupted write can have committed. Replay the same operation ID
/// with the same command to discover its result. Object I/O is outside this contract.
/// </remarks>
public interface IMetadataStore
{
    MetadataCapabilities Capabilities { get; }

    /// <summary>True when this instance is explicitly enlisted in a host transaction.</summary>
    bool IsEnlisted => false;

    /// <summary>Loads a consistent snapshot, including a retained tombstone if one exists.</summary>
    Task<FileSnapshot?> FindAsync(Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>Finds the original upload using ordinal owner scope and idempotency key semantics.</summary>
    Task<FileSnapshot?> FindUploadAsync(
        string ownerScope, string idempotencyKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pages in ascending ordinal order of canonical file IDs. Pass the last ID as the next cursor.
    /// The cursor excludes that row. Concurrent inserts before the cursor appear on a fresh traversal.
    /// </summary>
    Task<IReadOnlyList<FileSnapshot>> ListAsync(
        Guid? after, int limit, CancellationToken cancellationToken = default);

    /// <summary>Returns an ordinal cursor page restricted to one owner scope.</summary>
    async Task<IReadOnlyList<FileSnapshot>> ListScopeAsync(string ownerScope, Guid? after, int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScope);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        const int scanSize = 100;
        var matching = new List<FileSnapshot>(limit);

        while (true)
        {
            var page = await ListAsync(after, scanSize, cancellationToken);
            foreach (var file in page)
            {
                if (file.Upload.OwnerScope == ownerScope)
                    matching.Add(file);
                if (matching.Count == limit)
                    return matching;
            }

            if (page.Count < scanSize)
                return matching;

            after = page[^1].Id;
        }
    }

    /// <summary>
    /// Atomically checks the operation journal and expected revision, applies the change, and captures its
    /// optional event. A physical blob location is reserved by one file across the store. Successful
    /// commands advance the revision once. Conflicts and blocked commands do
    /// not mutate any data. A successful replay returns the original revision.
    /// </summary>
    Task<MetadataResult> ApplyAsync(MetadataCommand command, CancellationToken cancellationToken = default);
}