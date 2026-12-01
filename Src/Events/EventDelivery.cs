using FileManager.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Events;

public interface IFileEventHandler
{
    Task HandleAsync(MetadataEvent message, CancellationToken cancellationToken);
}

/// <summary>Durable position and lease for a single subscriber and logical file.</summary>
public sealed record EventCheckpoint(long Revision, long Acknowledged, int Attempts, DateTimeOffset Due,
    Guid? Lease = null, bool Failed = false)
{
    public static EventCheckpoint Initial { get; } = new(0, 0, 0, DateTimeOffset.MinValue);
}

/// <summary>Adapter port. Every read uses committed state and each checkpoint write compares its revision.</summary>
public interface IFileEventStore
{
    Task<MetadataEvent?> NextAsync(Guid fileId, long after, CancellationToken cancellationToken);
    Task<EventCheckpoint> GetAsync(Guid fileId, string subscriber, CancellationToken cancellationToken);
    Task<bool> CompareExchangeAsync(Guid fileId, string subscriber, EventCheckpoint expected,
        EventCheckpoint next, CancellationToken cancellationToken);
    Task PruneAsync(Guid fileId, long through, DateTimeOffset before, CancellationToken cancellationToken);
}

public sealed record EventDeliveryReport(Guid? Cursor, int Delivered, int Failed, int Pending, TimeSpan? OldestAge);

public interface IFileEventDispatcher
{
    Task<EventDeliveryReport> DispatchAsync(Guid? after = null, int limit = 100, CancellationToken cancellationToken = default);
    Task<bool> RedriveAsync(Guid fileId, string subscriber, CancellationToken cancellationToken = default);
}

internal sealed record EventSubscription(string Name, Func<IServiceProvider, IFileEventHandler> Resolve);
internal sealed class DelegateEventHandler(IServiceProvider services,
    Func<IServiceProvider, MetadataEvent, CancellationToken, Task> handle) : IFileEventHandler
{
    public async Task HandleAsync(MetadataEvent message, CancellationToken cancellationToken) =>
        await handle(services, message, cancellationToken);
}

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

internal sealed class EventDispatcher(IMetadataStore metadata, IEnumerable<EventSubscription> configured,
    IServiceProvider services, TimeProvider clock, ILogger<EventDispatcher>? logger = null) : IFileEventDispatcher
{
    private readonly ILogger<EventDispatcher> _logger = logger ?? NullLogger<EventDispatcher>.Instance;
    private readonly EventSubscription[] _subscriptions = configured.ToArray();

    public async Task<EventDeliveryReport> DispatchAsync(Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var store = GetStore();
        var page = await metadata.ListAsync(after, limit, cancellationToken);
        var delivered = 0;
        var failed = 0;
        var pending = 0;
        TimeSpan? oldest = null;

        foreach (var file in page)
        {
            var acknowledged = long.MaxValue;
            foreach (var subscriber in _subscriptions)
            {
                var state = await store.GetAsync(file.Id, subscriber.Name, cancellationToken);
                var message = await store.NextAsync(file.Id, state.Acknowledged, cancellationToken);
                if (message is not null)
                {
                    var age = clock.GetUtcNow() - message.OccurredAt;
                    if (oldest is null || oldest < age)
                        oldest = age;

                    var result = await DeliverAsync(store, subscriber, state, message, cancellationToken);
                    state = result.State;
                    if (result.Delivered)
                        delivered++;
                    else
                        pending++;
                    if (state.Failed)
                        failed++;
                }

                acknowledged = Math.Min(acknowledged, state.Acknowledged);
            }

            if (acknowledged is > 0 and < long.MaxValue)
                await store.PruneAsync(file.Id, acknowledged, clock.GetUtcNow().AddDays(-7), cancellationToken);
        }

        return new(page.Count == limit ? page[^1].Id : null, delivered, failed, pending, oldest);
    }

    public async Task<bool> RedriveAsync(Guid fileId, string subscriber, CancellationToken cancellationToken = default)
    {
        if (!_subscriptions.Any(value => value.Name == subscriber))
            throw new ArgumentException("Unknown event subscriber.", nameof(subscriber));

        var store = GetStore();
        var state = await store.GetAsync(fileId, subscriber, cancellationToken);
        return state.Failed && await store.CompareExchangeAsync(fileId, subscriber, state,
            state with { Revision = state.Revision + 1, Attempts = 0, Failed = false, Due = clock.GetUtcNow() },
            cancellationToken);
    }

    private IFileEventStore GetStore()
    {
        if (!metadata.Capabilities.HasFlag(MetadataCapabilities.EventCapture))
            throw new InvalidOperationException("Enable transactional event capture on the selected metadata adapter.");

        return services.GetRequiredService<IFileEventStore>();
    }

    private async Task<(EventCheckpoint State, bool Delivered)> DeliverAsync(IFileEventStore store,
        EventSubscription subscriber, EventCheckpoint state, MetadataEvent message, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (state.Failed || state.Due > now)
            return (state, false);

        var claimed = state with
        {
            Revision = state.Revision + 1, Lease = Guid.NewGuid(), Due = now.AddMinutes(2)
        };
        if (!await store.CompareExchangeAsync(message.FileId, subscriber.Name, state, claimed, ct))
            return (state, false);

        var next = claimed with { Revision = claimed.Revision + 1, Lease = null, Due = now };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            await using var handlerScope = services.CreateAsyncScope();
            await subscriber.Resolve(handlerScope.ServiceProvider).HandleAsync(message, timeout.Token);
            next = next with { Acknowledged = message.Sequence, Attempts = 0 };
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            var attempts = claimed.Attempts + 1;
            _logger.LogWarning("Delivery failed for event {EventId}, subscriber {Subscriber}, attempt {Attempt}, type {ErrorType}",
                message.Id, subscriber.Name, attempts, exception.GetType().Name);
            next = next with
            {
                Attempts = attempts, Failed = attempts >= 8,
                Due = clock.GetUtcNow().AddSeconds(Math.Min(3600, 5 * Math.Pow(2, attempts - 1)))
            };
        }

        ct.ThrowIfCancellationRequested();
        var saved = await store.CompareExchangeAsync(message.FileId, subscriber.Name, claimed, next, ct);
        return saved ? (next, next.Acknowledged == message.Sequence) : (state, false);
    }
}