using FileManager.Application.Contracts.Events;
using FileManager.Application.Interfaces.Events;
using FileManager.Infrastructure.BackgroundServices.Events;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FileManager.Application.Services.Events;

public static class FileEventRegistration
{
    /// <summary>Registers a scoped handler under a stable subscriber name.</summary>
    public static FileManagerBuilder AddEventHandler<T>(this FileManagerBuilder builder, string subscriber)
        where T : class, IFileEventHandler
    {
        builder.Services.TryAddScoped<T>();
        return Add(builder, subscriber, services => services.GetRequiredService<T>());
    }

    /// <summary>Lets a host forward events using its own publisher and DI scope.</summary>
    public static FileManagerBuilder AddEventHandler(this FileManagerBuilder builder, string subscriber,
        Func<IServiceProvider, MetadataEvent, CancellationToken, Task> handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return Add(builder, subscriber, services => new DelegateEventHandler(services, handle));
    }

    /// <summary>Starts polling in a generic host. Register at least one handler first.</summary>
    public static FileManagerBuilder EnableHostedEventDelivery(this FileManagerBuilder builder, TimeSpan? interval = null)
    {
        if (!builder.Services.Any(item => item.ImplementationInstance is EventSubscription))
            throw new InvalidOperationException("Register a file event handler before enabling hosted delivery.");

        var delay = interval ?? TimeSpan.FromSeconds(5);
        if (delay <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval));

        builder.Services.TryAddSingleton(new EventPolling(delay));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EventDeliveryWorker>());
        return builder;
    }

    private static FileManagerBuilder Add(FileManagerBuilder builder, string subscriber,
        Func<IServiceProvider, IFileEventHandler> resolve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriber);
        if (subscriber.Length > 128 || subscriber.Any(char.IsControl) ||
            builder.Services.Any(item => item.ImplementationInstance is EventSubscription existing && existing.Name == subscriber))
            throw new ArgumentException("Supply a unique stable subscriber name of up to 128 characters.", nameof(subscriber));

        builder.Services.AddSingleton(new EventSubscription(subscriber, resolve));
        builder.Services.TryAddScoped<IFileEventDispatcher, EventDispatcher>();
        return builder;
    }
}