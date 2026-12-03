using FilePorter.Domain.Enums;

namespace FilePorter.Application.Contracts;

public sealed record UploadTargetRes(Guid Id, RepresentationSlot Slot, string MediaType, Uri? Url, bool Published);