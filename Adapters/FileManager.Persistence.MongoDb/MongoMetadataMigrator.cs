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
        if (version is not null && version["Version"].AsInt32 > 1)
            throw new InvalidOperationException("The MongoDB FileManager schema is newer than this SDK.");

        var files = Builders<FileDocument>.IndexKeys;
        var children = Builders<ChildDocument>.IndexKeys;
        await IndexAsync(catalog.Files, files.Ascending(file => file.UploadKey), "upload_key", true, cancellationToken);
        await IndexAsync(catalog.Versions, children.Ascending(row => row.Location), "object_location", true, cancellationToken);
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

        var filter = new BsonDocument("_id", "catalog");
        var update = new BsonDocument("$max", new BsonDocument("Version", 1));
        await catalog.Schema.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, cancellationToken);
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