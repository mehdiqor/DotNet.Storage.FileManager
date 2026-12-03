using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Services.Scanning;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FilePorter.Infrastructure.BackgroundServices;

internal sealed class ScanRecoveryWorker(
    IServiceScopeFactory scopes,
    FileScanningOptions options,
    TimeProvider clock,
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
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}