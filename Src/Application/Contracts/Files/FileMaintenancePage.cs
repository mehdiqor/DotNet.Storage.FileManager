namespace FileManager.Application.Contracts.Files;

public sealed record FileMaintenancePage(IReadOnlyList<FileDeletionResult> Files, Guid? Cursor);