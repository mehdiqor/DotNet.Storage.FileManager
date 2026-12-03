using FilePorter.Application.Contracts;

namespace FilePorter.Application.Interfaces;

public interface IVirusScanningService
{
    Task<ScanResult> ScanAsync(
        Stream content,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<bool> HealthAsync(
        CancellationToken cancellationToken = default);
}