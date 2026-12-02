namespace FileManager.Application.Contracts.Files;

public sealed record FileTransferPage(IReadOnlyList<FileTransferResult> Files, Guid? Cursor);