using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Files;

public sealed record FileQuery(
    Guid? After = null,
    int Limit = 100,
    FileLifecycle? Status = null,
    HostReference? LinkedTo = null,
    FileEntity? Entity = null);