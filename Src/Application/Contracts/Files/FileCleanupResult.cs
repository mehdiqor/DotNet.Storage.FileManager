namespace FileManager.Application.Contracts.Files;

public sealed record FileCleanupResult(int Deleted, Guid? Cursor);