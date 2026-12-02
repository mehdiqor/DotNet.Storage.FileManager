namespace FileManager.Application.Contracts.Operations;

/// <summary>Persist MigrationId and the returned cursor when running a migration across multiple pages.</summary>
public sealed record StorageMigrationRequest(
    Guid MigrationId,
    string Source,
    string Destination,
    bool DryRun = true,
    bool RetireSource = false,
    Guid? After = null,
    int Limit = 100,
    long MaximumBytes = 512L * 1024 * 1024);