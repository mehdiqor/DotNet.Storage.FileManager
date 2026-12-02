using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadCompletionRes(Guid FileId, RepresentationSlot Slot, Guid BlobId);