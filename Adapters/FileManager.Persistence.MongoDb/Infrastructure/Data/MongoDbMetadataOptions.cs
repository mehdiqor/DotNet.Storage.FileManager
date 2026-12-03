namespace FileManager.Persistence.MongoDb;

/// <summary>Collection prefix for a compact catalog.</summary>
public sealed record MongoDbMetadataOptions(string CollectionPrefix = "fm");