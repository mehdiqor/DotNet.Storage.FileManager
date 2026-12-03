using System.Text.Json;
using FileManager.Persistence.MongoDb.Infrastructure.Data;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb.Infrastructure.Repositories;

internal sealed class MongoMetadataStore(
    IMongoClient client,
    string databaseName,
    MongoDbMetadataOptions options) : IMetadataStore
{
    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;
    private static readonly TransactionOptions Transaction = new(
        ReadConcern.Snapshot,
        ReadPreference.Primary,
        WriteConcern.WMajority);

    private readonly IMongoDatabase _database = client.GetDatabase(databaseName)
        .WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);

    private IMongoCollection<BsonDocument> Files => Collection("files");
    private IMongoCollection<BsonDocument> Sessions => Collection("upload_sessions");

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        using var list = await _database.ListCollectionNamesAsync(cancellationToken: cancellationToken);
        var names = (await list.ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        string[] legacy = ["schema", "versions", "references", "work", "events", "event_positions", "operations", "reference_slots"];
        if (legacy.Any(suffix => names.Contains(Name(suffix))) ||
            (names.Contains(Name("files")) || names.Contains(Name("upload_sessions"))) && !names.Contains(Name("schema_migrations")))
            throw new FilePorterCatalogException(FileError.LegacyCatalog);

        var hello = await _database.RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1),
            ReadPreference.Primary,
            cancellationToken);
        if ((!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid") ||
            !hello.TryGetValue("logicalSessionTimeoutMinutes", out var timeout) || timeout.IsBsonNull ||
            hello.GetValue("maxWireVersion", 0).ToInt32() < 13)
            throw new FilePorterCatalogException(FileError.UnsupportedCatalogTopology);

        var history = Collection("schema_migrations");
        var version = await history.Find(Filter.Eq("_id", "compact")).FirstOrDefaultAsync(cancellationToken);
        if (version is not null && version.GetValue("version", 0).AsInt32 != 1)
            throw new FilePorterCatalogException(FileError.UnsupportedCatalogVersion);
        if (version is null)
        {
            try
            {
                await history.InsertOneAsync(new BsonDocument { { "_id", "compact" }, { "version", 1 } },
                    cancellationToken: cancellationToken);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // A concurrent initializer inserted the version.
            }
        }

        await Files.Indexes.CreateManyAsync([
            Index("file_scope", false, "owner", "state", "_id"),
            Index("file_scan", false, "state", "scan_due", "_id"),
            Index("file_deletion", false, "owner", "delete_due", "_id")
        ], cancellationToken);
        await Sessions.Indexes.CreateManyAsync([
            Index("session_identity", true, "identity"),
            Index("session_cleanup", false, "owner", "cleanup_due", "_id")
        ], cancellationToken);
    }

    public async Task<CatalogFile?> FindFileAsync(Guid id, CancellationToken cancellationToken) =>
        await FindAsync<CatalogFile>(Files, Filter.Eq("_id", Key(id)), cancellationToken);

    public async Task<UploadSession?> FindSessionAsync(Guid id, CancellationToken cancellationToken) =>
        await FindAsync<UploadSession>(Sessions, Filter.Eq("_id", Key(id)), cancellationToken);

    public async Task<UploadSession?> FindUploadAsync(string identity, CancellationToken cancellationToken) =>
        await FindAsync<UploadSession>(Sessions, Filter.Eq("identity", identity), cancellationToken);

    public async Task<IReadOnlyList<CatalogFile>> ListAsync(
        string scope,
        Guid? after,
        int limit,
        CancellationToken cancellationToken) =>
        await QueryAsync<CatalogFile>(Files, Filter.Eq("owner", scope) & Filter.Eq("state", (int)FileLifecycle.Available) &
            Filter.Gt("_id", after is { } id ? Key(id) : ""), new BsonDocument("_id", 1), limit, cancellationToken);

    public async Task<IReadOnlyList<CatalogFile>> DueScansAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await QueryAsync<CatalogFile>(
            Files,
            Filter.Eq("state", (int)FileLifecycle.Available) & Filter.Lte("scan_due", now.UtcTicks),
            new BsonDocument { { "scan_due", 1 }, { "_id", 1 } },
            limit,
            cancellationToken);

    public async Task<IReadOnlyList<CatalogFile>> DueDeletionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await QueryAsync<CatalogFile>(
            Files,
            Filter.Eq("owner", scope) & Filter.Lte("delete_due", now.UtcTicks),
            new BsonDocument { { "delete_due", 1 }, { "_id", 1 } },
            limit,
            cancellationToken);

    public async Task<IReadOnlyList<UploadSession>> DueSessionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await QueryAsync<UploadSession>(
            Sessions,
            Filter.Eq("owner", scope) & Filter.Lte("cleanup_due", now.UtcTicks),
            new BsonDocument { { "cleanup_due", 1 }, { "_id", 1 } },
            limit,
            cancellationToken);

    public async Task<bool> CommitAsync(
        CatalogFile? originalFile,
        CatalogFile? file,
        UploadSession? originalSession,
        UploadSession? session,
        CancellationToken cancellationToken)
    {
        using var handle = await client.StartSessionAsync(cancellationToken: cancellationToken);
        try
        {
            return await handle.WithTransactionAsync(async (transaction, ct) =>
            {
                var fileDocument = file is null ? null : WriteFile(file with { Revision = Next(originalFile?.Revision) });
                var sessionDocument = session is null ? null : WriteSession(session with { Revision = Next(originalSession?.Revision) });
                if (!await WriteAsync(
                    Files,
                    transaction,
                    originalFile?.Id,
                    originalFile?.Revision,
                    fileDocument,
                    ct) ||
                    !await WriteAsync(
                        Sessions,
                        transaction,
                        originalSession?.Id,
                        originalSession?.Revision,
                        sessionDocument,
                        ct))
                    throw new RevisionConflict();

                return true;
            }, Transaction, cancellationToken);
        }
        catch (RevisionConflict)
        {
            return false;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private static async Task<bool> WriteAsync(
        IMongoCollection<BsonDocument> collection,
        IClientSessionHandle transaction,
        Guid? id,
        long? revision,
        BsonDocument? replacement,
        CancellationToken ct)
    {
        if (id is null)
        {
            if (replacement is not null)
                await collection.InsertOneAsync(transaction, replacement, cancellationToken: ct);

            return true;
        }

        var expected = Filter.Eq("_id", Key(id.Value)) & Filter.Eq("revision", revision);
        return replacement is null
            ? (await collection.DeleteOneAsync(transaction, expected, cancellationToken: ct)).DeletedCount == 1
            : (await collection.ReplaceOneAsync(
                transaction,
                expected,
                replacement,
                cancellationToken: ct)).MatchedCount == 1;
    }

    private static BsonDocument WriteFile(CatalogFile file)
    {
        var due = file.Main?.ScanDue;
        if (due is null || file.Thumbnail?.ScanDue < due)
            due = file.Thumbnail?.ScanDue;

        var row = new BsonDocument
        {
            { "_id", Key(file.Id) }, { "revision", file.Revision }, { "owner", file.OwnerScope },
            { "state", (int)file.State }, { "payload", JsonSerializer.Serialize(file) }
        };
        if (due is { } scan)
            row.Add("scan_due", scan.UtcTicks);
        if (file.DeleteAfter is { } delete)
            row.Add("delete_due", delete.UtcTicks);

        return row;
    }

    private static BsonDocument WriteSession(UploadSession session) => new()
    {
        { "_id", Key(session.Id) }, { "revision", session.Revision }, { "owner", session.OwnerScope },
        { "identity", session.Identity }, { "cleanup_due", session.CleanupAt.UtcTicks },
        { "payload", JsonSerializer.Serialize(session) }
    };

    private static async Task<T?> FindAsync<T>(
        IMongoCollection<BsonDocument> collection,
        FilterDefinition<BsonDocument> filter,
        CancellationToken ct) where T : class
    {
        var row = await collection.Find(filter).FirstOrDefaultAsync(ct);
        return row is null ? null : Read<T>(row);
    }

    private static async Task<IReadOnlyList<T>> QueryAsync<T>(
        IMongoCollection<BsonDocument> collection,
        FilterDefinition<BsonDocument> filter,
        BsonDocument order,
        int limit,
        CancellationToken ct)
    {
        var rows = await collection.Find(filter).Sort(order).Limit(limit).ToListAsync(ct);
        return rows.Select(Read<T>).ToArray();
    }

    private static T Read<T>(BsonDocument row)
    {
        if (!row.TryGetValue("payload", out var payload) || !payload.IsString)
            throw new FilePorterCatalogException(FileError.InvalidCatalogData);

        try
        {
            return JsonSerializer.Deserialize<T>(payload.AsString)
                ?? throw new FilePorterCatalogException(FileError.InvalidCatalogData);
        }
        catch (JsonException exception)
        {
            throw new FilePorterCatalogException(FileError.InvalidCatalogData, exception);
        }
    }

    private static CreateIndexModel<BsonDocument> Index(string name, bool unique, params string[] fields) =>
        new(new BsonDocument(fields.Select(field => new BsonElement(field, 1))), new CreateIndexOptions
        {
            Name = name,
            Unique = unique
        });

    private IMongoCollection<BsonDocument> Collection(string suffix) => _database.GetCollection<BsonDocument>(Name(suffix));
    private string Name(string suffix) => $"{options.CollectionPrefix}_{suffix}";
    private static string Key(Guid id) => id.ToString("N");
    private static long Next(long? revision) => revision is { } current ? checked(current + 1) : 0;

    private sealed class RevisionConflict() : FilePorterException(FileError.Conflict);
}