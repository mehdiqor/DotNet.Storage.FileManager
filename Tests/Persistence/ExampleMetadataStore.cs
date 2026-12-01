using FileManager.Persistence;

namespace FileManager.Tests.Persistence;

// An independent adapter used to exercise the public registration and transition APIs.
internal sealed class ExampleMetadataStore(ExampleMetadataDatabase database) : IMetadataStore
{
    public MetadataCapabilities Capabilities => MetadataCapabilities.None;

    public async Task<FileSnapshot?> FindAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await database.AccessAsync(() => database.Files.GetValueOrDefault(fileId), cancellationToken);

    public async Task<FileSnapshot?> FindUploadAsync(
        string ownerScope, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var key = MetadataTransitions.UploadKey(ownerScope, idempotencyKey);
        return await database.AccessAsync(() => database.Uploads.TryGetValue(key, out var fileId)
            ? database.Files[fileId]
            : null, cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListAsync(
        Guid? after, int limit, CancellationToken cancellationToken = default) =>
        await database.AccessAsync(() => database.Files.Values
            .Where(file => after is null || file.Id.CompareTo(after.Value) > 0)
            .OrderBy(file => file.Id).Take(limit).ToArray(), cancellationToken);

    public async Task<MetadataResult> ApplyAsync(MetadataCommand command, CancellationToken cancellationToken = default)
    {
        var fingerprint = MetadataTransitions.Fingerprint(command);
        return await database.AccessAsync(() =>
        {
            if (database.Operations.TryGetValue(command.OperationId, out var previous))
            {
                return previous.Fingerprint == fingerprint
                    ? previous.Result with { Outcome = MetadataOutcome.Replayed }
                    : new(MetadataOutcome.Conflict, command.FileId);
            }

            var (result, next) = MetadataTransitions.Apply(database.Files.GetValueOrDefault(command.FileId), command);
            if (next is null)
                return result;

            var blob = command switch
            {
                AttachVerifiedBlob attach => attach.Blob,
                SwitchRepresentation replace => replace.Blob,
                _ => null
            };
            if (blob is not null && !database.Locations.Add(MetadataTransitions.BlobLocationKey(blob)))
                return new(MetadataOutcome.Conflict, command.FileId);

            if (command is ClaimUpload claim)
            {
                var key = MetadataTransitions.UploadKey(claim.Session.OwnerScope, claim.Session.IdempotencyKey);
                if (!database.Uploads.TryAdd(key, next.Id))
                    return new(MetadataOutcome.Conflict, command.FileId);
            }

            database.Files[next.Id] = next;
            database.Operations.Add(command.OperationId, (fingerprint, result));
            return result;
        }, cancellationToken);
    }
}

internal sealed class ExampleMetadataDatabase : IDisposable
{
    private readonly SemaphoreSlim _mutex = new(1);

    internal Dictionary<Guid, FileSnapshot> Files { get; } = [];
    internal HashSet<string> Locations { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, Guid> Uploads { get; } = new(StringComparer.Ordinal);
    internal Dictionary<Guid, (string Fingerprint, MetadataResult Result)> Operations { get; } = [];

    internal async Task<T> AccessAsync<T>(Func<T> access, CancellationToken cancellationToken)
    {
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            return access();
        }
        finally
        {
            _mutex.Release();
        }
    }

    public void Dispose() => _mutex.Dispose();
}