using FileManager.Application.Contracts.Events;
using FileManager.Application.Interfaces.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FileManager.Infrastructure.BackgroundServices.Events;

internal sealed class EventDeliveryWorker(IServiceScopeFactory scopes, EventPolling options,
    TimeProvider clock, ILogger<EventDeliveryWorker>? logger = null) : BackgroundService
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
                    var dispatcher = scope.ServiceProvider.GetRequiredService<IFileEventDispatcher>();
                    cursor = (await dispatcher.DispatchAsync(cursor, cancellationToken: stoppingToken)).Cursor;
                }
                while (cursor is not null);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger?.LogWarning("Event delivery pass failed with {ErrorType}", exception.GetType().Name);
            }

            await Task.Delay(options.Interval, clock, stoppingToken);
        }
    }
}