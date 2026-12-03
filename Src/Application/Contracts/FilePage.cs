namespace FilePorter.Application.Contracts.Files;

public sealed record FilePage(IReadOnlyList<FileRes> Files, Guid? Cursor);