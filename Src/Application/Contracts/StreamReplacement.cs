namespace FilePorter.Application.Contracts;

public sealed record StreamReplacement(
    Guid SessionId,
    StreamUploadPart? Main = null,
    StreamUploadPart? Thumbnail = null);