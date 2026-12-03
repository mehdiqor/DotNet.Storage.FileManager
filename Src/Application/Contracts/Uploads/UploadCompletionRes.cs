using FileManager.Domain.Enums;

namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadCompletionRes(Guid FileId, RepresentationSlot Slot, Guid RepresentationId);