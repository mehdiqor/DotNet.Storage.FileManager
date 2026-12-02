# FilePorter SDK for .NET 10

FilePorter is a public NuGet SDK for .NET applications that manage files. A developer should be able to install the core and the adapters they need, register them in the host’s dependency injection (DI) container, and upload, attach and read a file using the same public API across providers. This is the specification for the planned release.

## Product boundary

The two reference applications supplied examples of useful file behavior. Their adoption, namespaces, business entities, identity services, message contracts, configuration keys and deployment conventions are outside the release contract. The SDK defines portable concepts such as an owner scope, purpose, file ID, representation, host reference and lifecycle event. The host supplies its policies, identities, business records and infrastructure.

Keep public types small, documented and consistent. Separate metadata persistence from byte storage, authorization from identity, scan verdict from availability, and internal recovery work from external event delivery. A console consumer should be as natural to configure as an ASP.NET Core host.

## Consumer configuration

The following sketches describe the proposed API shape. The implementation must compile equivalent examples against packed NuGet artifacts. Names and package IDs will be finalized during API review.

```csharp
var connection = configuration.GetConnectionString("FileMetadata")
    ?? throw new InvalidOperationException("Missing FileMetadata connection string.");

services.AddFileManager(files =>
{
    files.UsePostgreSql(connection);
    files.UseS3(configuration.GetSection("Files:Objects"));
});
```

Switching metadata providers changes the registration and the installed adapter. File operations and object storage configuration stay portable. The MongoDB adapter can reuse the host’s existing client. Event handling is a separate choice.

```csharp
services.AddFileManager(files =>
{
    files.UseMongoDb(mongoClient, databaseName: "file_catalog");
    files.UseS3(configuration.GetSection("Files:Objects"));
    files.AddEventHandler<AuditFileEvents>();
});
```

| Host choice | Proposed registration | Acceptance condition |
| --- | --- | --- |
| SQL Server | `UseSqlServer(...)` | Reference and host record share a native transaction. |
| MySQL | `UseMySql(...)` | Collation, index limits and duplicate writes pass the common tests. |
| PostgreSQL | `UsePostgreSql(...)` | Rollback and concurrent worker claims pass on a real database. |
| SQLite | `UseSqlite(...)` | A file-backed database passes restart, contention and upgrade tests. |
| MongoDB | `UseMongoDb(client, databaseName)` | Transactions use the same client and active session on a supported topology. |
| Another database | Install and register a conforming adapter | The common suite can run without a core change. |

Each metadata provider supports durable idempotency, conditional updates, reference retention, atomic work records and event capture when enabled. Advertise supported engine, driver, topology and feature combinations only after verification. Object bytes can live in S3, MinIO or SeaweedFS independently of that choice.

## Behavior and verification

| ID | Public behavior | Evidence required for release |
| --- | --- | --- |
| F01 | Stream uploads and selective stream replacements accept non-seekable input, caller-scoped idempotency, purpose limits, filename and signature checks, server-computed SHA-256 and cancellation. | A replay returns the original ID. Changed content conflicts. Memory remains bounded and partial writes are recoverable. |
| F02 | Direct upload sessions expose stable IDs, expiry, independent main/thumbnail targets, metadata edits and selective replacement. Explicit completion, storage notification and polling converge. A canceled session stops publication of unfinished targets. | Reorder and repeat callbacks. Check exact declared length independently of the maximum. Mismatches never publish invalid content. |
| F03 | Verified bytes may be reused within the permitted scope, provider and policy. Logical files retain separate identities, access and lifetimes. | Race identical uploads and delete one reference. The other file stays readable. Client-provided hashes alone never authorize reuse. |
| F04 | Read metadata, single/batch files, linked files and pending/status queries. Support authorized key/hash lookup, existence, streaming downloads, expiring links and HTTP byte ranges. | Check access, storage length, 200/206/416, cancellation, safe filename, response headers, stream disposal and provider-specific link expiry. |
| F05 | Attach, detach and replace file sets on host records, transfer or remove an owner scope, and perform authorized or trusted bulk deletion. | Host-owned transactions make a record and its attachment visible together. Rollback, cleanup races and replay retain referential integrity. |
| F06 | When an enabled malware scanner is unavailable, allow authorized reads of otherwise valid bytes and mark them Unscanned. Automatically rescan those bytes after recovery. | Test restart, concurrent workers, replacement and shared content. Clean keeps availability. Infected quarantines affected content, invalidates caches and blocks new reads and links. |
| F07 | Process eligible media under configurable schedules and resource limits. Switch to a verified smaller representation under the same logical file ID. Preserve the format by default and require separate host approval by purpose for conversion. | Verify content fidelity, minimum savings, lease recovery, original fallback and delayed cleanup. |
| F08 | Expose lifecycle events to interested hosts. A host can ignore events, handle them locally or forward them using an integration it owns. | A host with zero handlers can complete the whole file lifecycle. Subscribed hosts see versioned events only for committed changes. |
| F09 | Support storage health, selection, bulk operations, signed URL capabilities, reconciliation, expired sessions and resumable migration across providers and buckets. | Verify copies by content, keep resumable progress and recheck references before optional removal at the source. |
| F10 | Provide a tested import guide for generic historical records. | Preserve file IDs, attachments, thumbnail links, active representation, ownership and real scan state. Run import examples twice on fixtures. |
| F11 | Support SQL Server, MySQL, PostgreSQL, SQLite and MongoDB as first-party metadata adapters. Publish the provider extension contract. | Install each adapter through host DI and run common persistence, failure and concurrency tests on its real engine. |
| F12 | Ship a public NuGet package family targeting .NET 10 with optional HTTP, processing, database and storage integrations. | Restore from packed artifacts into fresh hosts. Check dependencies, compatibility, docs, license, symbols, versioning and publication readiness. |

## Events and transactions

The host owns the database commit. A file reference and the host record that uses it can share a relational transaction or a MongoDB transaction on the same deployment and session. A database rollback also discards related pending notifications. Object storage operations use verification and compensating cleanup across this boundary.

The proposed public event envelope carries a stable event ID, kind, schema version, file ID, representation version when relevant, timestamp and correlation information. A host registers an async handler through DI. The handler decides whether to update a local projection, publish to a broker, or send a notification over a connection it owns. Transport libraries and routing details belong to that handler.

The proposed durable mode stores an outgoing record with the file change and delivers it after commit. Handlers must tolerate replay after a crash. Keep per-subscriber progress and document ordering within a file. An installation with no handlers needs no delivery worker or event transport. Validation, cleanup and recovery scanning still run independently. Expose stable error keys and let hosts localize user-facing messages.

## Action plans

Work through the numbered plans in dependency order. Each document includes implementation steps and observable acceptance criteria. Database adapters 03 and 04 can be developed independently once plan 02 is stable.

1. [Define and package the public .NET 10 API](Action_Plans/01-publicPackage-implemented.md)
2. [Design provider contracts and host DI](Action_Plans/02-persistenceContracts-implemented.md)
3. [Implement SQL Server, MySQL, PostgreSQL and SQLite](Action_Plans/03-relationalProviders-implemented.md)
4. [Implement MongoDB and prove provider extensibility](Action_Plans/04-mongoProvider-implemented.md)
5. [Implement object storage and both upload paths](Action_Plans/05-storageUploads-implemented.md)
6. [Implement reads, access, attachments and deletion](Action_Plans/06-accessAndReferences-implemented.md)
7. [Expose optional transport-neutral lifecycle events](Action_Plans/07-eventDelivery-implemented.md)
8. [Implement scanning and outage recovery](Action_Plans/08-scanningAndRecovery-implemented.md)
9. [Implement optimization, cleanup and storage migration](Action_Plans/09-mediaAndOperations-implemented.md)
10. [Prove independent adoption and prepare NuGet publication](Action_Plans/10-adoptionAndRelease-implemented.md)

## Design and release review

Evaluate the API through three clean consumers: a console app with no events, a web host with transactional attachments, and a worker with an event handler it owns. Verify supported combinations with real stores, inject failures at storage/database boundaries and publish measured performance conditions. Track the scope by F01–F12 and the matching plan criteria. Package IDs, adapter versions and benchmark baselines remain implementation checks.