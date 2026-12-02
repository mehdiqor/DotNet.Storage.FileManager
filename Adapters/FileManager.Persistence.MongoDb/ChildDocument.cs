using MongoDB.Bson.Serialization.Attributes;

namespace FileManager.Persistence.MongoDb;

internal sealed record ChildDocument(
    [property: BsonId] string Id, string FileId, long Sequence, string Payload,
    string? Location = null, long? Due = null, bool Retired = false);