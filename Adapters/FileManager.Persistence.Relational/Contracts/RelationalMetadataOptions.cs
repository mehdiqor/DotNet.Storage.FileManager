namespace FileManager.Persistence.Relational.Infrastructure.Data;

/// <summary>Names for a compact catalog. A specified schema must already exist.</summary>
public sealed record RelationalMetadataOptions(string TablePrefix = "fm", string? Schema = null);