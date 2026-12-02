namespace FileManager.Infrastructure.Repositories;

public sealed record ClaimUpload(Guid FileId, Guid OperationId, DateTimeOffset At, UploadSession Session)
    : MetadataCommand(FileId, OperationId, 0, At)
{
    public UploadBatch? Batch { get; init; }
}