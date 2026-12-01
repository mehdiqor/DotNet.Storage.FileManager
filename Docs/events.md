# Lifecycle events

Set `CaptureEvents: true` on the selected metadata adapter and register one or more stable subscriber names using `AddEventHandler<T>(name)`. An alternative overload accepts a delegate that resolves the host's publisher from its own scope. The SDK keeps brokers and routing out of its package graph. File operations with default options create no events or subscriber checkpoints.

Call `EnableHostedEventDelivery()` for generic-host polling, or use `IFileEventDispatcher.DispatchAsync` from a dedicated host worker scope. Follow the returned cursor to finish a pass and start the next pass from the beginning. Avoid running the dispatcher on the connection or session involved in a host write transaction. Capture writes a versioned immutable envelope within that transaction. Dispatch reads committed rows and invokes handlers outside database transactions.

The envelope includes a stable event ID, the file revision as its sequence, UTC occurrence time, an optional representation ID, correlation and scope. Old lifecycle concepts map to UploadStarted, RepresentationValidated, FileAvailable, RepresentationUpdated, ReferenceAdded, ReferenceRemoved, DeletionRequested and FileDeleted. RepresentationValidated includes availability when a main representation is published. Invalid staged content emits UploadRejected. Scanner transitions carry a verdict and shared content identifier. Envelopes omit file contents, storage keys, digests and URLs.

Delivery is at least once. Deduplicate using the event ID within a subscriber. Acknowledgements and leases are independent per file and subscriber. Each cursor pass attempts the earliest unacknowledged event for each file and subscriber. An earlier failure delays later transitions for that subscriber and file. After eight attempts use `RedriveAsync` to reset the failed position. Its delivery ID is the stable pair of subscriber name and event ID. A crash after the handler side effect may repeat that event. Backlog counts and age describe the heads encountered on the requested page. Acknowledged event payloads older than seven days are pruned through the lowest checkpoint among configured subscribers. Use the same subscriber set across workers for one catalog. Newly added subscribers receive retained history.

```csharp
files.AddEventHandler("audit", (services, message, ct) =>
    services.GetRequiredService<IAuditPublisher>().PublishAsync(message, ct));
```