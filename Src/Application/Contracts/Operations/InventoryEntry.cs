namespace FileManager.Application.Contracts.Operations;

public sealed record InventoryEntry(string Key, bool EligibleForRemoval, bool Removed);