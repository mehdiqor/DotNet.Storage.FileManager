using FileManager.Application.Interfaces.Events;

namespace FileManager.Application.Contracts.Events;

internal sealed record EventSubscription(string Name, Func<IServiceProvider, IFileEventHandler> Resolve);