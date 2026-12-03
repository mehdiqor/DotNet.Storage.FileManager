using FileManager.Domain.Enums;

namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadTargetRes(
    Guid Id,
    RepresentationSlot Slot,
    string MediaType,
    Uri? Url,
    bool Published);