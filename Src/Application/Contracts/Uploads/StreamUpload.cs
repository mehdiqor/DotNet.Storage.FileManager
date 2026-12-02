namespace FileManager.Application.Contracts.Uploads;

public sealed record StreamUpload(
    string IdempotencyKey,
    string Purpose,
    string Name,
    Stream Content,
    UploadContent Upload,
    string? Title = null,
    StreamUploadPart? Thumbnail = null);