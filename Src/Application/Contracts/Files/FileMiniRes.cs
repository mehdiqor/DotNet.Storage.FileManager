namespace FileManager.Application.Contracts.Files;

public sealed record FileMiniRes(Guid Id, string? Url, string Name, string? Title = null);