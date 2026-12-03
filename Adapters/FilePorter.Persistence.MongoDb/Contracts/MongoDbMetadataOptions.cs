namespace FilePorter.Persistence.MongoDb.Contracts;

/// <summary>Collection prefix for a compact catalog.</summary>
public sealed record MongoDbMetadataOptions(string CollectionPrefix = "fm");