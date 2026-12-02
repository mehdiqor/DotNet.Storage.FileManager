using System.Security.Cryptography;
using System.Text;
using FileManager.Infrastructure.Repositories;
using MongoDB.Driver;
using static FileManager.Persistence.MongoDb.MongoCatalog;

namespace FileManager.Persistence.MongoDb;

internal sealed class MongoFileChildren(MongoCatalog catalog)
{
    internal async Task<IReadOnlyList<FileSnapshot>> HydrateManyAsync(IClientSessionHandle session,
        IReadOnlyList<FileDocument> rows, CancellationToken ct)
    {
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
    }

    internal async Task StoreChangesAsync(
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
                new ChildDocument($"{id}:{Key(blob.Id)}", id, next.Revision, Write(blob), blob.ContentAnchorId is null ? MetadataTransitions.BlobLocationKey(blob) : null),
                cancellationToken: ct);
        }

        foreach (var removed in (current?.Versions ?? []).Where(blob => next.Versions.All(version => version.Id != blob.Id)))
            await catalog.Versions.UpdateOneAsync(session, row => row.Id == $"{id}:{Key(removed.Id)}",
                Builders<ChildDocument>.Update.Set(row => row.Retired, true), cancellationToken: ct);

        await ReconcileAsync(catalog.References, session, current?.References ?? [], next.References,
            reference => new ChildDocument($"{id}:{Hash(Write(reference))}", id, next.Revision, Write(reference)), ct);
        await ReconcileAsync(catalog.Work, session, current?.Work ?? [], next.Work,
            work => new ChildDocument($"{id}:{Key(work.Id)}", id, next.Revision, Write(work), Due: work.NotBefore.UtcTicks), ct);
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

    internal async Task<FileSnapshot> HydrateAsync(IClientSessionHandle session, FileDocument file, CancellationToken ct)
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

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}