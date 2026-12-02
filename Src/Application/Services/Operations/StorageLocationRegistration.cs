using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Application.Services.Operations;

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