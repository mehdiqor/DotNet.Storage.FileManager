namespace FileManager.Infrastructure.Repositories;

/// <summary>Outcome of an atomic command.</summary>
public enum MetadataOutcome { Applied, Replayed, Conflict, Missing, Blocked }