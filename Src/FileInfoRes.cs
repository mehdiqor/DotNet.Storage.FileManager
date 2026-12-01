using FileManager.Domain.Enums;

namespace FileManager;

/// <summary>A snapshot of a file and its current storage metadata.</summary>
public sealed record FileInfoRes(
    Guid Id,
    string Name,
    string ContentType,
    long Size,
    string StorageKey,
    StorageProvider Provider,
    string? Hash,
    FileStatus Status,
    DateTimeOffset CreatedAt);