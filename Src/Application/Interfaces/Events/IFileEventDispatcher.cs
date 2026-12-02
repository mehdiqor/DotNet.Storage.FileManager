using FileManager.Application.Contracts.Events;

namespace FileManager.Application.Interfaces.Events;

public interface IFileEventDispatcher
{
    Task<EventDeliveryReport> DispatchAsync(
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<bool> RedriveAsync(
        Guid fileId,
        string subscriber,
        CancellationToken cancellationToken = default);
}