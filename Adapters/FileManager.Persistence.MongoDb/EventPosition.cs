using MongoDB.Bson.Serialization.Attributes;

namespace FileManager.Persistence.MongoDb;

internal sealed record EventPosition([property: BsonId] string Id, long Revision, string Payload);