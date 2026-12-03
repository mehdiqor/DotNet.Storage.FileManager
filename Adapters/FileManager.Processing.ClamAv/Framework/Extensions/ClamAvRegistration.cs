using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Processing.ClamAv;

public static class ClamAvRegistration
{
    public static FilePorterBuilder UseClamAv(this FilePorterBuilder builder, ClamAvOptions configuration,
        FileScanningOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.Server) || configuration.Port is <= 0 or > 65535 ||
            configuration.MaxFileSizeBytes < 0 || configuration.ConnectionTimeoutSeconds <= 0 ||
            configuration.ScanTimeoutSeconds <= 0)
            throw new ArgumentException("Supply a valid ClamAV endpoint, size limit and timeouts.", nameof(configuration));

        builder.Services.AddSingleton(configuration);
        builder.Services.AddSingleton<IVirusScanningService, ClamAvScanningService>();
        return builder.EnableScanning(options);
    }
}