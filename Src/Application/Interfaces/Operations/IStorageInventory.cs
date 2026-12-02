using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;

namespace FileManager.Application.Interfaces.Operations;

public interface IStorageInventory
{
    string GetAreaIdentity(StorageArea area);

    Task<bool> HealthAsync(
        string storageIdentity,
        CancellationToken cancellationToken = default);

    Task<InventoryResult> ReconcileAsync(
        FileActor actor,
        Guid fileId,
        string storageIdentity,
        string? after = null,
        int limit = 100,
        bool dryRun = true,
        CancellationToken cancellationToken = default);
}