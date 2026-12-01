using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb;

internal sealed record FileDocument(
    [property: BsonId] string Id, string UploadKey, long Revision, string Payload, string? OwnerKey = null);

internal sealed record ChildDocument(
    [property: BsonId] string Id, string FileId, long Sequence, string Payload,
    string? Location = null, long? Due = null, bool Retired = false);

internal sealed record OperationDocument(
    [property: BsonId] string Id, string Fingerprint, string FileId, long Revision);

internal sealed class MongoCatalog(IMongoClient client, string databaseName, MongoDbMetadataOptions options)
{
    internal static readonly TransactionOptions Transaction = new(
        ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);

    private readonly IMongoDatabase _database = client.GetDatabase(databaseName);
    private volatile bool _topologyVerified;

    internal IMongoClient Client => client;
    internal bool CaptureEvents => options.CaptureEvents;
    internal IMongoCollection<FileDocument> Files => Collection<FileDocument>("files");
    internal IMongoCollection<ChildDocument> Versions => Collection<ChildDocument>("versions");
    internal IMongoCollection<ChildDocument> References => Collection<ChildDocument>("references");
    internal IMongoCollection<ChildDocument> Work => Collection<ChildDocument>("work");
    internal IMongoCollection<ChildDocument> Events => Collection<ChildDocument>("events")
        .WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    internal IMongoCollection<EventPosition> EventPositions => Collection<EventPosition>("event_positions")
        .WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    internal IMongoCollection<OperationDocument> Operations => Collection<OperationDocument>("operations");
    internal IMongoCollection<BsonDocument> Schema => Collection<BsonDocument>("schema");

    internal async Task EnsureTransactionSupportAsync(CancellationToken ct)
    {
        if (_topologyVerified)
            return;

        var hello = await _database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1),
            ReadPreference.Primary, ct);
        if ((!hello.Contains("setName") && hello.GetValue("msg", "").AsString != "isdbgrid") ||
            !hello.TryGetValue("logicalSessionTimeoutMinutes", out var timeout) || timeout.IsBsonNull ||
            hello.GetValue("maxWireVersion", 0).ToInt32() < 13)
            throw new InvalidOperationException("FileManager requires MongoDB 5.0 or later with transactions on a replica set or sharded cluster.");

        _topologyVerified = true;
    }

    internal static string Key(Guid id) => id.ToString("N");
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value);
    internal static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value)
        ?? throw new InvalidDataException("Invalid MongoDB FileManager payload.");

    private IMongoCollection<T> Collection<T>(string suffix) =>
        _database.GetCollection<T>($"{options.CollectionPrefix}_{suffix}");
}