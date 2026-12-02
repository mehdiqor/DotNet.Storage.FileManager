namespace FileManager.Infrastructure.Repositories;

/// <summary>A lease token fences completion by workers under a previous claim.</summary>
public sealed record MetadataWork(
    Guid Id, MetadataWorkKind Kind, DateTimeOffset NotBefore, Guid? LeaseId = null, DateTimeOffset? LeaseUntil = null, int Attempts = 0, Guid? TargetBlob = null);