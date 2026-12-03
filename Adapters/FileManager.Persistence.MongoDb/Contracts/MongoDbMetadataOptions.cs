namespace FileManager.Persistence.MongoDb.Infrastructure.Data;

/// <summary>Collection prefix for a compact catalog.</summary>
public sealed record MongoDbMetadataOptions(string CollectionPrefix = "fm");