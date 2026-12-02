using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces;

namespace FileManager.Application.Services.Operations;

internal sealed class StorageLocations(IObjectStorage primary, IServiceProvider services, IEnumerable<RegisteredLocation> locations, IEnumerable<AreaRoute> routes)
{
    internal IObjectStorage Default => primary;
    internal IObjectStorage Primary => For(StorageArea.Permanent);

    internal IObjectStorage For(StorageArea area)
    {
        var route = routes.SingleOrDefault(value => value.Area == area);
        return route is null ? primary : Find(route.Identity) ??
            throw new InvalidOperationException("The selected storage area has no registered location.");
    }

    internal IObjectStorage? Find(string identity)
    {
        if (primary.Identity == identity)
            return primary;

        IObjectStorage? match = null;
        foreach (var registration in locations)
        {
            var storage = registration.Resolve(services);
            if (storage.Identity != identity)
                continue;
            if (match is not null)
                throw new InvalidOperationException("Storage identities must be unique within a catalog.");

            match = storage;
        }

        return match;
    }
}