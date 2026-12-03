namespace FilePorter.Application.Contracts.Uploads;

public sealed record StreamReplacement(
    Guid SessionId,
    StreamUploadPart? Main = null,
    StreamUploadPart? Thumbnail = null);