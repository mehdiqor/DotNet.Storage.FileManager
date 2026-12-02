namespace FileManager.AspNetCore.Application.Contracts;

public sealed record CompleteUploadRequest(string? ExpectedVersion = null);