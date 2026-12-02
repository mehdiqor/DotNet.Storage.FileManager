using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Events;

public interface IFileEventHandler
{
    Task HandleAsync(MetadataEvent message, CancellationToken cancellationToken);
}