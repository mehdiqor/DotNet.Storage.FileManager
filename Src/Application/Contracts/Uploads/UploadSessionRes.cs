namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadSessionRes(
    Guid FileId,
    Guid SessionId,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<UploadTargetRes> Targets,
    bool Canceled = false);