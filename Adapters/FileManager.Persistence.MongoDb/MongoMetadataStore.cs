using MongoDB.Bson;
using System.Security.Cryptography;
using System.Text;
using FileManager.Application.Services.Events;
using FileManager.Infrastructure.Repositories;
using MongoDB.Driver;
using static FileManager.Persistence.MongoDb.MongoCatalog;

namespace FileManager.Persistence.MongoDb;

internal sealed class MongoMetadataStore(MongoCatalog catalog, IClientSessionHandle? transaction = null) : IMongoMetadataStore
{
    public bool IsEnlisted => transaction is not null;

    public MetadataCapabilities Capabilities => MetadataCapabilities.HostTransactions |
        (catalog.CaptureEvents ? MetadataCapabilities.EventCapture : MetadataCapabilities.None);

    public async Task<IMetadataStore> EnlistAsync(IClientSessionHandle session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (transaction is not null || !session.IsInTransaction || !ReferenceEquals(session.Client, catalog.Client))
            throw new ArgumentException("Use an active transaction from the exact MongoDB client registered for FileManager.", nameof(session));

        await catalog.EnsureTransactionSupportAsync(cancellationToken);
        return new MongoMetadataStore(catalog, session);
    }

    public async Task FenceReferenceAsync(string ownerScope, HostReference reference, CancellationToken cancellationToken)
    {
        if (transaction is null || !transaction.IsInTransaction)
            throw new InvalidOperationException("Enlist the metadata store in the host transaction first.");

        var key = MetadataTransitions.ReferenceKey(ownerScope, reference);
        await catalog.ReferenceSlots.UpdateOneAsync(transaction,
            Builders<BsonDocument>.Filter.Eq("_id", key),
            Builders<BsonDocument>.Update.Inc("revision", 1),
            new UpdateOptions { IsUpsert = true }, cancellationToken);
    }

    public async Task<FileSnapshot?> FindAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await InTransactionAsync(async (session, ct) =>
        {
            var row = await catalog.Files.Find(session, file => file.Id == Key(fileId)).FirstOrDefaultAsync(ct);
            return row is null ? null : await HydrateAsync(session, row, ct);
        }, cancellationToken);

    public async Task<IReadOnlyList<FileSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fileIds.Count, 1000);
        if (fileIds.Count == 0)
            return [];

        return await InTransactionAsync<IReadOnlyList<FileSnapshot>>(async (session, ct) =>
        {
            var rows = await catalog.Files.Find(session,
                Builders<FileDocument>.Filter.In(row => row.Id, fileIds.Select(Key))).ToListAsync(ct);
            var ids = rows.Select(row => row.Id).ToArray();
            if (ids.Length == 0)
                return [];

            var filter = Builders<ChildDocument>.Filter.In(row => row.FileId, ids) &
                Builders<ChildDocument>.Filter.Ne(row => row.Retired, true);
            var versions = (await catalog.Versions.Find(session, filter).SortBy(row => row.Sequence).ThenBy(row => row.Id).ToListAsync(ct))
                .ToLookup(row => row.FileId);
            var references = (await catalog.References.Find(session, filter).SortBy(row => row.Sequence).ThenBy(row => row.Id).ToListAsync(ct))
                .ToLookup(row => row.FileId);
            var work = (await catalog.Work.Find(session, filter).SortBy(row => row.Sequence).ThenBy(row => row.Id).ToListAsync(ct))
                .ToLookup(row => row.FileId);

            return rows.Select(row => Read<FileSnapshot>(row.Payload) with
            {
                Versions = [.. versions[row.Id].Select(value => Read<BlobVersion>(value.Payload))],
                References = [.. references[row.Id].Select(value => Read<HostReference>(value.Payload))],
                Work = [.. work[row.Id].Select(value => Read<MetadataWork>(value.Payload))]
            }).ToArray();
        }, cancellationToken);
    }

    public async Task<FileSnapshot?> FindUploadAsync(
        string ownerScope, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var key = MetadataTransitions.UploadKey(ownerScope, idempotencyKey);
        return await InTransactionAsync(async (session, ct) =>
        {
            var row = await catalog.Files.Find(session, file => file.UploadKey == key).FirstOrDefaultAsync(ct);
            return row is null ? null : await HydrateAsync(session, row, ct);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListAsync(
        Guid? after, int limit, CancellationToken cancellationToken = default) =>
        await ListCoreAsync(Builders<FileDocument>.Filter.Empty, after, limit, cancellationToken);

    public async Task<IReadOnlyList<FileSnapshot>> ListScopeAsync(
        string ownerScope, Guid? after, int limit, CancellationToken cancellationToken = default)
    {
        var owner = MetadataTransitions.ScopeKey(ownerScope);
        return await ListCoreAsync(Builders<FileDocument>.Filter.Eq(file => file.OwnerKey, owner), after, limit,
            cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListMatchingAsync(string ownerScope, MetadataLookup filter,
        Guid? after, int limit, CancellationToken cancellationToken) =>
        await ListCoreAsync(Builders<FileDocument>.Filter.AnyEq(row => row.LookupKeys,
            MetadataLookupKeys.For(ownerScope, filter)), after, limit, cancellationToken);

    public async Task<MetadataResult> ApplyAsync(MetadataCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var fingerprint = MetadataTransitions.Fingerprint(command);

        try
        {
            return await InTransactionAsync((session, ct) => ApplyCoreAsync(session, command, fingerprint, ct),
                cancellationToken);
        }
        catch (MongoWriteException exception) when (transaction is null &&
                                                   exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return await InTransactionAsync((session, ct) => ReplayAsync(session, command, fingerprint, ct),
                cancellationToken) ?? new(MetadataOutcome.Conflict, command.FileId);
        }
    }

    private async Task<IReadOnlyList<FileSnapshot>> ListCoreAsync(
        FilterDefinition<FileDocument> filter, Guid? after, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        if (after is { } cursor)
            filter &= Builders<FileDocument>.Filter.Gt(file => file.Id, Key(cursor));

        return await InTransactionAsync(async (session, token) =>
        {
            var files = await catalog.Files.Find(session, filter, new FindOptions { Collation = Collation.Simple })
                .SortBy(file => file.Id).Limit(limit).ToListAsync(token);
            var results = new List<FileSnapshot>(files.Count);

            foreach (var file in files)
                results.Add(await HydrateAsync(session, file, token));

            return results;
        }, ct);
    }

    private async Task<T> InTransactionAsync<T>(
        Func<IClientSessionHandle, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        if (transaction is { } host)
        {
            if (!host.IsInTransaction)
                throw new InvalidOperationException("The host MongoDB transaction has ended.");

            return await action(host, ct);
        }

        await catalog.EnsureTransactionSupportAsync(ct);
        using var session = await catalog.Client.StartSessionAsync(cancellationToken: ct);
        return await session.WithTransactionAsync(action, Transaction, ct);
    }

    private async Task<MetadataResult> ApplyCoreAsync(IClientSessionHandle session, MetadataCommand command,
        string fingerprint, CancellationToken ct)
    {
        var replay = await ReplayAsync(session, command, fingerprint, ct);
        if (replay is not null)
            return replay;

        var id = Key(command.FileId);
        var row = await catalog.Files.Find(session, file => file.Id == id).FirstOrDefaultAsync(ct);
        var current = row is null ? null : await HydrateAsync(session, row, ct);
        var (result, next) = MetadataTransitions.Apply(current, command);
        if (next is null)
            return result;

        var snapshot = next with { Versions = [], References = [], Work = [] };
        var updated = new FileDocument(id, MetadataTransitions.UploadLookupKey(next.Upload), next.Revision,
            Write(snapshot), MetadataTransitions.ScopeKey(next.Upload.OwnerScope),
            MetadataLookupKeys.For(next).Distinct(StringComparer.Ordinal).ToArray());

        if (row is null)
        {
            await catalog.Files.InsertOneAsync(session, updated, cancellationToken: ct);
        }
        else
        {
            var change = await catalog.Files.ReplaceOneAsync(session,
                file => file.Id == id && file.Revision == row.Revision, updated, cancellationToken: ct);
            if (change.MatchedCount == 0)
                return new(MetadataOutcome.Conflict, command.FileId);
        }

        await StoreChangesAsync(session, current, next, ct);
        if (catalog.CaptureEvents && LifecycleEvents.From(command, next) is { } message)
        {
            await catalog.Events.InsertOneAsync(session,
                new(Key(message.Id), id, next.Revision, Write(message), Due: message.OccurredAt.UtcTicks), cancellationToken: ct);
        }

        await catalog.Operations.InsertOneAsync(session,
            new(Key(command.OperationId), fingerprint, id, next.Revision), cancellationToken: ct);
        return result;
    }

    private async Task StoreChangesAsync(
        IClientSessionHandle session, FileSnapshot? current, FileSnapshot next, CancellationToken ct)
    {
        var id = Key(next.Id);
        foreach (var blob in next.Versions.Except(current?.Versions ?? []))
        {
            var previous = current?.Versions.FirstOrDefault(value => value.Id == blob.Id);
            if (previous is null)
                await InsertVersionAsync(blob);
            else
                await catalog.Versions.UpdateOneAsync(session, row => row.Id == $"{id}:{Key(blob.Id)}",
                    Builders<ChildDocument>.Update.Set(row => row.Payload, Write(blob)), cancellationToken: ct);
        }

        async Task InsertVersionAsync(BlobVersion blob)
        {
            await catalog.Versions.InsertOneAsync(session,
                new($"{id}:{Key(blob.Id)}", id, next.Revision, Write(blob), blob.ContentAnchorId is null ? MetadataTransitions.BlobLocationKey(blob) : null),
                cancellationToken: ct);
        }

        foreach (var removed in (current?.Versions ?? []).Where(blob => next.Versions.All(version => version.Id != blob.Id)))
            await catalog.Versions.UpdateOneAsync(session, row => row.Id == $"{id}:{Key(removed.Id)}",
                Builders<ChildDocument>.Update.Set(row => row.Retired, true), cancellationToken: ct);

        await ReconcileAsync(catalog.References, session, current?.References ?? [], next.References,
            reference => new($"{id}:{Hash(Write(reference))}", id, next.Revision, Write(reference)), ct);
        await ReconcileAsync(catalog.Work, session, current?.Work ?? [], next.Work,
            work => new($"{id}:{Key(work.Id)}", id, next.Revision, Write(work), Due: work.NotBefore.UtcTicks), ct);
    }

    private static async Task ReconcileAsync<T>(IMongoCollection<ChildDocument> collection, IClientSessionHandle session,
        IEnumerable<T> before, IEnumerable<T> after, Func<T, ChildDocument> project, CancellationToken ct)
    {
        var changes = before.Except(after).Select(project).ToDictionary(document => document.Id);
        foreach (var item in after.Except(before).Select(project))
        {
            changes.Remove(item.Id);
            await collection.ReplaceOneAsync(session, row => row.Id == item.Id, item,
                new ReplaceOptions { IsUpsert = true }, ct);
        }

        if (changes.Count > 0)
            await collection.DeleteManyAsync(session, Builders<ChildDocument>.Filter.In(row => row.Id, changes.Keys), cancellationToken: ct);
    }

    private async Task<FileSnapshot> HydrateAsync(IClientSessionHandle session, FileDocument file, CancellationToken ct)
    {
        var versions = await ChildrenAsync(catalog.Versions, session, file.Id, ct);
        var references = await ChildrenAsync(catalog.References, session, file.Id, ct);
        var work = await ChildrenAsync(catalog.Work, session, file.Id, ct);
        return Read<FileSnapshot>(file.Payload) with
        {
            Versions = [.. versions.Select(row => Read<BlobVersion>(row.Payload))],
            References = [.. references.Select(row => Read<HostReference>(row.Payload))],
            Work = [.. work.Select(row => Read<MetadataWork>(row.Payload))]
        };
    }

    private static async Task<List<ChildDocument>> ChildrenAsync(IMongoCollection<ChildDocument> collection,
        IClientSessionHandle session, string file, CancellationToken ct) =>
        await collection.Find(session, Builders<ChildDocument>.Filter.Eq(row => row.FileId, file) &
                Builders<ChildDocument>.Filter.Ne(row => row.Retired, true))
            .SortBy(row => row.Sequence).ThenBy(row => row.Id).ToListAsync(ct);

    private async Task<MetadataResult?> ReplayAsync(IClientSessionHandle session, MetadataCommand command,
        string fingerprint, CancellationToken ct)
    {
        var existing = await catalog.Operations.Find(session, row => row.Id == Key(command.OperationId))
            .FirstOrDefaultAsync(ct);
        if (existing is null)
            return null;

        return existing.Fingerprint == fingerprint
            ? new(MetadataOutcome.Replayed, Guid.ParseExact(existing.FileId, "N"), existing.Revision)
            : new(MetadataOutcome.Conflict, command.FileId);
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}