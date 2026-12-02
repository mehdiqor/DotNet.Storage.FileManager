namespace FileManager.Infrastructure.Repositories;

/// <summary>A durable claim for one scoped upload intent.</summary>
public sealed record UploadSession(
    string OwnerScope, string IdempotencyKey, string Purpose, string Name, DateTimeOffset ExpiresAt,
    string? Title = null, bool IsContentAnchor = false, string? OriginalOwnerScope = null);