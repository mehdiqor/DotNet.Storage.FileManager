namespace FileManager.AspNetCore.Application.Contracts;

public sealed record FileIdsRequest(IReadOnlyCollection<Guid> FileIds);