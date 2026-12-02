namespace FileManager.Application.Contracts.Files;

public sealed record FileDeletionResult(Guid FileId, DeletionOutcome Outcome);