namespace FileManager.Persistence.Relational;

/// <summary>Names and optional event capture for one metadata catalog.</summary>
/// <param name="TablePrefix">A lowercase identifier, beginning with a letter, up to 24 characters.</param>
/// <param name="Schema">An existing host schema or a schema to create through explicit migration.</param>
/// <param name="CaptureEvents">Stores a supplied command event in the same commit when enabled.</param>
public sealed record RelationalMetadataOptions(
    string TablePrefix = "fm", string? Schema = null, bool CaptureEvents = false);