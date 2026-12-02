using MongoDB.Bson.Serialization.Attributes;

namespace FileManager.Persistence.MongoDb;

internal sealed record OperationDocument(
    [property: BsonId] string Id, string Fingerprint, string FileId, long Revision);