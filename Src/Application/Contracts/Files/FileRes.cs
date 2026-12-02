using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Files;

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