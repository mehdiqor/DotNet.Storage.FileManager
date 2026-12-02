using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;

namespace FileManager.Application.Interfaces.Operations;

public interface IStorageMigration
{
    Task<StorageMigrationPage> RunAsync(
        FileActor actor,
        StorageMigrationRequest request,
        CancellationToken cancellationToken = default);
}