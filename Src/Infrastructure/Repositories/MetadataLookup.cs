namespace FileManager.Infrastructure.Repositories;

/// <summary>One scoped filter that a metadata adapter can resolve with an index.</summary>
public sealed record MetadataLookup(FileLifecycle? Status = null, HostReference? Reference = null,
    string? StorageKey = null, string? Digest = null);