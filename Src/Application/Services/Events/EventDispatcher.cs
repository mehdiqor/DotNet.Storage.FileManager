using FileManager.Application.Contracts.Events;
using FileManager.Application.Interfaces.Events;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Events;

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

        return new EventDeliveryReport(page.Count == limit ? page[^1].Id : null, delivered, failed, pending, oldest);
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
            Revision = state.Revision + 1,
            Lease = Guid.NewGuid(),
            Due = now.AddMinutes(2)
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
                Attempts = attempts,
                Failed = attempts >= 8,
                Due = clock.GetUtcNow().AddSeconds(Math.Min(3600, 5 * Math.Pow(2, attempts - 1)))
            };
        }

        ct.ThrowIfCancellationRequested();
        var saved = await store.CompareExchangeAsync(message.FileId, subscriber.Name, claimed, next, ct);
        return saved ? (next, next.Acknowledged == message.Sequence) : (state, false);
    }
}