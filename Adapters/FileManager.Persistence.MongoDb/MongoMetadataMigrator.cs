using FileManager.Infrastructure.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb;

internal sealed class MongoMetadataMigrator(MongoCatalog catalog) : IMongoMetadataMigrator
{
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await catalog.EnsureTransactionSupportAsync(cancellationToken);
        var version = await catalog.Schema.Find(new BsonDocument("_id", "catalog"))
            .FirstOrDefaultAsync(cancellationToken);
        if (version is not null && version["Version"].AsInt32 > 3)
            throw new InvalidOperationException("The MongoDB FileManager schema is newer than this SDK.");

        var files = Builders<FileDocument>.IndexKeys;
        var children = Builders<ChildDocument>.IndexKeys;
        await IndexAsync(catalog.Files, files.Ascending(file => file.UploadKey), "upload_key", true, cancellationToken);
        await catalog.Versions.Indexes.CreateOneAsync(new CreateIndexModel<ChildDocument>(
            children.Ascending(row => row.Location), new CreateIndexOptions<ChildDocument>
            {
                Name = "object_location_physical",
                Unique = true,
                Collation = Collation.Simple,
                PartialFilterExpression = new BsonDocument("Location", new BsonDocument("$type", "string"))
            }), cancellationToken: cancellationToken);
        using var indexes = await catalog.Versions.Indexes.ListAsync(cancellationToken);
        if ((await indexes.ToListAsync(cancellationToken)).Any(index => index["name"] == "object_location"))
            await catalog.Versions.Indexes.DropOneAsync("object_location", cancellationToken);
        await IndexAsync(catalog.Versions, children.Ascending(row => row.FileId).Ascending(row => row.Sequence),
            "version_history", false, cancellationToken);
        await IndexAsync(catalog.References, children.Ascending(row => row.FileId).Ascending(row => row.Sequence),
            "file_references", false, cancellationToken);
        await IndexAsync(catalog.Work, children.Ascending(row => row.FileId).Ascending(row => row.Due),
            "file_work", false, cancellationToken);
        await IndexAsync(catalog.Events, children.Ascending(row => row.FileId).Ascending(row => row.Sequence),
            "file_event_revision", true, cancellationToken);
        await IndexAsync(catalog.Operations, Builders<OperationDocument>.IndexKeys.Ascending(row => row.FileId),
            "file_operations", false, cancellationToken);

        await IndexAsync(catalog.Files, files.Ascending(file => file.OwnerKey).Ascending(file => file.Id),
            "owner_files", false, cancellationToken);
        await BackfillOwnersAsync(cancellationToken);

        await catalog.ReferenceSlots.Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("revision"),
                new CreateIndexOptions { Name = "revision" }), cancellationToken: cancellationToken);
        await IndexAsync(catalog.Files, files.Ascending(file => file.LookupKeys).Ascending(file => file.Id),
            "lookup_files", false, cancellationToken);
        await BackfillLookupsAsync(cancellationToken);

        var filter = new BsonDocument("_id", "catalog");
        var update = new BsonDocument("$max", new BsonDocument("Version", 3));
        await catalog.Schema.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, cancellationToken);
    }

    private async Task BackfillLookupsAsync(CancellationToken ct)
    {
        var filters = Builders<FileDocument>.Filter;
        var missing = filters.Eq(row => row.LookupKeys, null);
        var store = new MongoMetadataStore(catalog);
        while (true)
        {
            var page = await catalog.Files.Find(missing).Limit(100).ToListAsync(ct);
            if (page.Count == 0)
                return;

            var snapshots = await store.FindManyAsync(page.Select(row => Guid.ParseExact(row.Id, "N")).ToArray(), ct);
            foreach (var file in snapshots)
            {
                var filter = missing & filters.Eq(row => row.Id, MongoCatalog.Key(file.Id)) &
                    filters.Eq(row => row.Revision, file.Revision);
                var keys = MetadataLookupKeys.For(file).Distinct(StringComparer.Ordinal).ToArray();
                await catalog.Files.UpdateOneAsync(filter,
                    Builders<FileDocument>.Update.Set(row => row.LookupKeys, keys), cancellationToken: ct);
            }
        }
    }

    private async Task BackfillOwnersAsync(CancellationToken ct)
    {
        var filters = Builders<FileDocument>.Filter;
        var withoutOwner = filters.Eq(file => file.OwnerKey, null);
        while (true)
        {
            var page = await catalog.Files.Find(withoutOwner).SortBy(file => file.Id).Limit(100).ToListAsync(ct);
            foreach (var file in page)
            {
                var snapshot = MongoCatalog.Read<FileSnapshot>(file.Payload);
                var owner = MetadataTransitions.ScopeKey(snapshot.Upload.OwnerScope);
                await catalog.Files.UpdateOneAsync(withoutOwner & filters.Eq(row => row.Id, file.Id) &
                    filters.Eq(row => row.Revision, file.Revision),
                    Builders<FileDocument>.Update.Set(row => row.OwnerKey, owner), cancellationToken: ct);
            }

            if (page.Count == 0)
                return;
        }
    }

    private static async Task IndexAsync<T>(IMongoCollection<T> collection, IndexKeysDefinition<T> keys,
        string name, bool unique, CancellationToken ct)
    {
        var index = new CreateIndexModel<T>(keys, new CreateIndexOptions
        {
            Name = name,
            Unique = unique,
            Collation = Collation.Simple
        });
        await collection.Indexes.CreateOneAsync(index, cancellationToken: ct);
    }
}