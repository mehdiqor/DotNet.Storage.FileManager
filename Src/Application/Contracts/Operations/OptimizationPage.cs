namespace FileManager.Application.Contracts.Operations;

public sealed record OptimizationPage(IReadOnlyList<OptimizationItem> Files, Guid? Cursor);