namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadNotice(string Store, Guid FileId, Guid SessionId, Guid TargetId, string Key, string Version);