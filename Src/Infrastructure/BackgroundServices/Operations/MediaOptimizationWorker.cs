using FileManager.Application.Contracts.Operations;
using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FileManager.Infrastructure.BackgroundServices.Operations;

internal sealed class MediaOptimizationWorker(IServiceScopeFactory scopes, MediaOptimizationOptions options,
    TimeProvider clock, ILogger<MediaOptimizationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(options.PollInterval ?? TimeSpan.FromMinutes(1), clock, stoppingToken);

            try
            {
                Guid? cursor = null;
                IReadOnlyList<FileSnapshot> page;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
                    var optimizer = scope.ServiceProvider.GetRequiredService<RepresentationOptimizer>();
                    page = await metadata.ListAsync(cursor, 100, stoppingToken);
                    foreach (var file in page)
                    {
                        await optimizer.RunForFileAsync(file, RepresentationSlot.Main, stoppingToken);
                        if (file.ThumbnailBlobId is null)
                            continue;

                        var latest = await metadata.FindAsync(file.Id, stoppingToken);
                        if (latest is not null)
                            await optimizer.RunForFileAsync(latest, RepresentationSlot.Thumbnail, stoppingToken);
                    }

                    cursor = page.Count == 100 ? page[^1].Id : null;
                }
                while (cursor is not null);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Media processing pass failed with {ErrorType}", exception.GetType().Name);
            }
        }
    }
}