namespace FilePorter.Application.Contracts;

public sealed record FileMiniRes(Guid Id, string? Url, string Name, string? Title = null);