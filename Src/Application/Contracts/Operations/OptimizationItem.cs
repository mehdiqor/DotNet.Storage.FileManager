namespace FileManager.Application.Contracts.Operations;

public sealed record OptimizationItem(Guid FileId, OptimizationOutcome Outcome);