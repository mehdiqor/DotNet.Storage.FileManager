# 07 — Expose optional transport-neutral lifecycle events

## Objective

Let a host ignore events, handle them in-process or forward them through its own infrastructure. Preserve committed state when delivery fails.

## Scope and affected areas

Public immutable event envelopes, consumer registration, optional delivery records and dispatch worker.

## Implementation steps

1. Define a versioned envelope with event ID, kind, UTC occurrence time, file ID, immutable representation/version where relevant, aggregate sequence and optional correlation/scope. Include upload, validation, scan, availability, update, reference changes, rejection and deletion. Exclude secrets, signed URLs and storage credentials.
2. Make observation opt-in through host DI. With no subscriber, file operations and internal recovery workers work normally. Internal scan and cleanup jobs have their own durable records. Build on the existing IEventPublisher concept and map previous lifecycle events in the SDK upgrade guide.
3. Expose a small async sink or handler that accepts the envelope and CancellationToken. The host owns implementation, serialization, routing and transport. Provide an in-memory recording example and a delegate that hands data to a host-owned publisher.
4. When durable delivery is enabled, append the event with the state mutation in the same provider transaction. Dispatch only committed records. Use stable delivery IDs, per-subscriber acknowledgement, leasing, retry with backoff and a re-drive path for failed deliveries. Order related file transitions per subscription. Document at-least-once delivery and deduplication by event ID.
5. Handle the host-owned transaction explicitly. Rollback cancels pending outgoing records. A crash after host acknowledgement and before the SDK checkpoint can replay the event. Limit payload retention and expose backlog/failure diagnostics.

## Acceptance criteria

- [ ] A consumer with zero event configuration can upload, rescan, read and delete. No transport package, broker endpoint or connection is required.
- [ ] A test subscriber receives only committed events on SQL and MongoDB. Its exception cannot undo the committed file or stop independent internal jobs.
- [ ] After restart, retries preserve event IDs; independent subscribers can recover without repeating acknowledged deliveries unnecessarily.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 02–04. The outbox is a proposed delivery mechanism for hosts that enable it. RabbitMQ, sockets and SignalR are examples of host choices.

## Deviations

Hosts can enable a generic-host poller or drive the portable dispatcher from a dedicated scope. A subscriber needs only the configured catalog and its own handler. See [the delivery contract](../events.md).