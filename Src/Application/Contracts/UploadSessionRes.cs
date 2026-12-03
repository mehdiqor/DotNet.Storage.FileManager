namespace FilePorter.Application.Contracts;

public sealed record UploadSessionRes(
    Guid FileId,
    Guid SessionId,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<UploadTargetRes> Targets,
    bool Canceled = false);