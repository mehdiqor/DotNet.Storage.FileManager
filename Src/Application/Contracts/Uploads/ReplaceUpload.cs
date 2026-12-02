namespace FileManager.Application.Contracts.Uploads;

public sealed record ReplaceUpload(Guid SessionId, UploadContent? Main = null, UploadContent? Thumbnail = null);