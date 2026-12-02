using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Import;

public sealed record HistoricalRepresentation(
    Guid Id,
    string Store,
    string Key,
    string Sha256,
    long Length,
    string MediaType,
    BlobScan? Scan = null,
    string? VersionId = null,
    bool Shared = false);