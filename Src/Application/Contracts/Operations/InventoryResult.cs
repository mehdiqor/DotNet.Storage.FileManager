namespace FileManager.Application.Contracts.Operations;

public sealed record InventoryResult(IReadOnlyList<InventoryEntry> Objects, string? Cursor);