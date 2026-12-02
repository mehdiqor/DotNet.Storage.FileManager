using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces.Scanning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FileManager.Infrastructure.BackgroundServices.Scanning;

internal sealed class ScanRecoveryWorker(IServiceScopeFactory scopes, FileScanningOptions options,
    TimeProvider clock, ILogger<ScanRecoveryWorker>? logger = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Guid? cursor = null;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var recovery = scope.ServiceProvider.GetRequiredService<IFileScanRecovery>();
                    cursor = (await recovery.RunAsync(cursor, cancellationToken: stoppingToken)).Cursor;
                }
                while (cursor is not null);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger?.LogWarning("Scan recovery pass failed with {ErrorType}", exception.GetType().Name);
            }

            await Task.Delay(options.Interval, clock, stoppingToken);
        }
    }
}