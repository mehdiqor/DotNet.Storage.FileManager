namespace FileManager.Persistence.MongoDb;

/// <summary>Collection naming and optional transactional event capture.</summary>
public sealed record MongoDbMetadataOptions(string CollectionPrefix = "fm", bool CaptureEvents = false);