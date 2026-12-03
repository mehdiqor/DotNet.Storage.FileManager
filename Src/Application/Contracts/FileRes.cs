using FilePorter.Domain.Enums;

namespace FilePorter.Application.Contracts;

public sealed record FileRes(
    Guid Id,
    string Name,
    string? Title,
    string Purpose,
    FileLifecycle Status,
    DateTimeOffset CreatedAt,
    long Revision,
    string? MediaType,
    long? Length,
    FileMiniRes? Content,
    FileMiniRes? Thumbnail,
    ScanVerdict Scan = ScanVerdict.Disabled,
    ScanReason? ScanReason = null,
    ScanVerdict? ThumbnailScan = null);