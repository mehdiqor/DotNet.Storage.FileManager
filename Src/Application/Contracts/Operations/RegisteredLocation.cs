using FileManager.Application.Interfaces;

namespace FileManager.Application.Contracts.Operations;

internal sealed record RegisteredLocation(Func<IServiceProvider, IObjectStorage> Resolve);