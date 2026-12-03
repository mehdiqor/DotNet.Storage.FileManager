using FilePorter.Domain.Enums;

namespace FilePorter.Application.Contracts;

public sealed record UploadCompletionRes(Guid FileId, RepresentationSlot Slot, Guid RepresentationId);