using FilePorter.Domain.Enums;

namespace FilePorter.Application.Contracts.Uploads;

public sealed record UploadCompletionRes(Guid FileId, RepresentationSlot Slot, Guid RepresentationId);