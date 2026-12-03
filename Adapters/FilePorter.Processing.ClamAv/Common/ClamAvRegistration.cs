using FilePorter.Processing.ClamAv.Contracts;
using FilePorter.Processing.ClamAv.Infrastructure;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Processing.ClamAv.Common;

public static class ClamAvRegistration
{
    public static FilePorterBuilder UseClamAv(
        this FilePorterBuilder builder,
        ClamAvOptions configuration,
        FileScanningOptions options)
    {
        FilePorterConfigurationException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.Server) || configuration.Port is <= 0 or > 65535 ||
            configuration.MaxFileSizeBytes < 0 || configuration.ConnectionTimeoutSeconds <= 0 ||
            configuration.ScanTimeoutSeconds <= 0)
            throw new FilePorterConfigurationException("Supply a valid ClamAV endpoint, size limit and timeouts.", nameof(configuration));

        builder.Services.AddSingleton(configuration);
        builder.Services.AddSingleton<IVirusScanningService, ClamAvScanningService>();
        return builder.EnableScanning(options);
    }
}