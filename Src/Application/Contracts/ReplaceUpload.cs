namespace FilePorter.Application.Contracts;

public sealed record ReplaceUpload(Guid SessionId, UploadContent? Main = null, UploadContent? Thumbnail = null);