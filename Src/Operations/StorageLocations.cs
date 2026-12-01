using FileManager.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Operations;

public enum StorageArea { Temporary, Permanent, Raw, Quarantine }

internal sealed record AreaRoute(StorageArea Area, string Identity);

internal sealed record RegisteredLocation(Func<IServiceProvider, IObjectStorage> Resolve);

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

public static class StorageLocationRegistration
{
    public static FileManagerBuilder RouteStorageArea(this FileManagerBuilder builder, StorageArea area, string identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity);
        if (!Enum.IsDefined(area) || builder.Services.Any(item => item.ImplementationInstance is AreaRoute route && route.Area == area))
            throw new ArgumentException("Configure each known storage area only once.", nameof(area));

        builder.Services.AddSingleton(new AreaRoute(area, identity));
        return builder;
    }

    /// <summary>Registers a host-owned bucket or adapter for reads, migration and cleanup by its stable identity.</summary>
    public static FileManagerBuilder AddStorageLocation(this FileManagerBuilder builder,
        Func<IServiceProvider, IObjectStorage> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        builder.Services.AddSingleton(new RegisteredLocation(resolve));
        return builder;
    }
}