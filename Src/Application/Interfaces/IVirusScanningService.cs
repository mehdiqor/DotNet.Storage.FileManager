using FileManager.Application.Contracts;

namespace FileManager.Application.Interfaces;

/// <summary>Scans an immutable stream from its current position. The caller retains stream ownership.</summary>
public interface IVirusScanningService
{
    /// <summary>Read through the complete input before returning an authoritative verdict.</summary>
    Task<ScanResult> ScanAsync(
        Stream content,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<bool> HealthAsync(
        CancellationToken cancellationToken = default);
}