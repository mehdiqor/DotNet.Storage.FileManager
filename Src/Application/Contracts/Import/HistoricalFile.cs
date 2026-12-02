using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Import;

public sealed record HistoricalFile(
    Guid Id,
    string OwnerScope,
    string Purpose,
    string Name,
    DateTimeOffset CreatedAt,
    HistoricalRepresentation Main,
    HistoricalRepresentation? Thumbnail = null,
    IReadOnlyList<HostReference>? References = null,
    string? Title = null);