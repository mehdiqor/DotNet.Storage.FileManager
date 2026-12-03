using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Services.Scanning;
using FileManager.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FileManager.Infrastructure.BackgroundServices;

internal sealed class ScanRecoveryWorker(IServiceScopeFactory scopes, FileScanningOptions options, TimeProvider clock,
    FilePorterLog<ScanRecoveryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Interval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ScanRecovery>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                log.WorkerFailure();
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}