namespace FileManager.Application.Contracts.Files;

public sealed record FileTransferResult(Guid FileId, TransferOutcome Outcome);