using MongoDB.Bson.Serialization.Attributes;

namespace FileManager.Persistence.MongoDb;

internal sealed record FileDocument(
    [property: BsonId] string Id, string UploadKey, long Revision, string Payload, string? OwnerKey = null, string[]? LookupKeys = null);