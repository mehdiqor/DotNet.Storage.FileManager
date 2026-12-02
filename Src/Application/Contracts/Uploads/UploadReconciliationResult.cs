namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadReconciliationResult(int Completed, Guid? Cursor);