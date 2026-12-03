namespace FilePorter.Application.Contracts;

public sealed record StoredObject(long Length, string? ETag, string? VersionId = null, string? MediaType = null);