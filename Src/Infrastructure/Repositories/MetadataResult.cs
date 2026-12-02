namespace FileManager.Infrastructure.Repositories;

/// <summary>Outcome and the revision relevant to that command.</summary>
public sealed record MetadataResult(MetadataOutcome Outcome, Guid FileId, long? Revision = null);