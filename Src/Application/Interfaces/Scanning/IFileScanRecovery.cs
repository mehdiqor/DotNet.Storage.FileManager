using FileManager.Application.Contracts.Scanning;

namespace FileManager.Application.Interfaces.Scanning;

public interface IFileScanRecovery
{
    Task<ScanRecoveryReport> RunAsync(
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);
}