namespace FilePorter.Application.Contracts;

public sealed record FilePage(IReadOnlyList<FileRes> Files, Guid? Cursor);