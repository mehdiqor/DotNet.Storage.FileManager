namespace FileManager.Application.Contracts.Uploads;

public sealed record DirectUpload(
    string IdempotencyKey,
    string Purpose,
    string Name,
    UploadContent Main,
    UploadContent? Thumbnail = null,
    string? Title = null);