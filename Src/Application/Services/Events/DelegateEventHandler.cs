using FileManager.Application.Interfaces.Events;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Events;

internal sealed class DelegateEventHandler(IServiceProvider services,
    Func<IServiceProvider, MetadataEvent, CancellationToken, Task> handle) : IFileEventHandler
{
    public async Task HandleAsync(MetadataEvent message, CancellationToken cancellationToken) =>
        await handle(services, message, cancellationToken);
}