# FilePorter compact release specification

FilePorter manages private bytes and a scoped logical file ID for a .NET 10 host. The host authenticates the actor, provides an authorization policy and owns all business relationships. It records file IDs with its business records in its own transaction and checks retained references before calling deletion. The host may emit events after successful operations, perform owner changes in its own business model and migrate older data through its own tools.

## Contract

Configure via `AddFilePorter(Action<FilePorterBuilder>)` in `FilePorter.Common`. Adapter projects and assemblies use the `FilePorter` prefix. Their registration and option types live in the corresponding `.Common` and `.Contracts` namespaces. Supply exactly one metadata adapter and one storage adapter using typed inputs or host-owned clients. Call `InitializeFilePorterAsync` before using the service or starting scan recovery. Resolve the scoped `IFileService` for stream upload and replacement, direct session begin/status/cancel/complete, metadata and scope listing, full and ranged streaming, signed download, deletion and cleanup. The host retains input stream ownership and disposes download responses. Its authorization policy receives operation, actor, scope, optional file and purpose. The default policy denies all operations.

Errors reported by FilePorter and its adapters derive from `FilePorterException` and carry a stable `FileError` code. Operation, configuration, catalog and provider failures have distinct derived types. Metadata and object-storage failures that reach the file service, catalog initialization or download stream carry their original exceptions in `InnerException`. An existing `FilePorterException` keeps its type and code. Cancellation follows the .NET `OperationCanceledException` contract. Errors thrown by host callbacks outside provider calls keep their original types.

## Catalog and lifecycle

Per prefix, the catalog contains three tables or collections including schema history. `files` stores logical file data, active main and optional thumbnail, revision and expiry for requested deletion. Each slot stores the exact object identity, SHA-256, media type, length, verdict, scan due time, lease token and attempt count. `upload_sessions` stores two independent upload targets at most, scoped retry identity, intent fingerprint, signed staging expiry, immutable final attempt keys, committed result and retirement pointers. `schema_migrations` records compact version 1. Index owner-scoped listing, session identity and cleanup, deletion and scan work. A legacy prefix must be rejected before schema changes. The host supplies any named SQL schema. MongoDB requires transactions on a replica set or sharded deployment.

An upload intent can be replayed until the session expires (15 minutes by default). A new upload key is scoped to the actor and owner, and a replacement key is also scoped to a file. Changed declarations or stream bytes conflict during that window. After expiry and before cleanup, an existing key reports expiry. Once purged, it can start a new upload. Each file allows one unfinished session and up to eight retained sessions, including finished sessions. Each target permits four write claims during the window. A competing finalizer may see a conflict or the recorded result. Cancellation stops further publication, with already-published targets still active. Issued staging links keep their original expiry. Replacement requires an available file.

Direct completion uses a provider version or conditional ETag when opening staging, verifies caller declarations, and copies verified bytes to a uniquely owned final key. Both upload paths claim and record the key before writing. They verify the saved bytes and publish the file pointer and replay result with one atomic conditional change. A lost persistence response can be recovered by re-reading or replaying. Pending files stay out of listing. Retired bytes remain accessible through previously issued signed links until their expiry. A delete immediately hides the file and blocks new reads and signing, then schedules physical cleanup. The host invokes bounded owner-scoped cleanup. Session cleanup happens after staging expiry and the write lease, and after the signed-link grace period for any retired representation. Cleanup conditionally fences the expired session before touching object keys. Metadata is purged only after its referenced cleanup succeeds. Object storage implementations must honor request cancellation and fence or finish writes within the configured lease.

## F01–F12 release checks

| ID | Behavior and verification |
| --- | --- |
| F01 | Stream upload and selective replacement accept non-seekable streams. Verify purpose, names, exact length and SHA-256 declarations. Test cancellation, equal replay and changed-input conflict. |
| F02 | Direct upload uses stable target IDs and staging links, status, cancellation and explicit completion. Test mismatches, overwrites, exact version reads, independent targets and racing finalizers. |
| F03 | Identical uploads use distinct keys. Test lost commit responses, committed replay, and deletion of one file leaving the other readable. |
| F04 | Verify scope, permission, metadata, pagination, typed inclusive byte ranges, signed lifetime and response disposal. The host maps its own HTTP ranges and status responses. |
| F05 | The host owns attachments and retention. Verify that deletion hides a file, respects the signed-link grace period and leaves other logical files intact. |
| F06 | During scanner outage serve authorized full and ranged streams marked Unscanned, and refuse signing. Recovery claims due work by conditional update, and applies clean or infected only to matching bytes and lease. Test restart, two workers, lease expiry, replacement and deletion. |
| F07 | Validate original declarations before optional bounded inline optimization. Preserve format by default. Allow approved conversions per purpose. Invalid or insufficiently smaller output falls back to original. Verify the served digest, content type, length and verdict on both upload paths. |
| F08 | Hosts emit their own events after successful FilePorter operations. No FilePorter event store or worker participates in file operations. |
| F09 | FilePorter cleans expired staging, abandoned attempts and retired or deleted objects. Test retries, lease protection, expiry and bounded batches. |
| F10 | A fresh prefix installs the compact schema. Test legacy rejection with no partial installation. Historical import and in-place conversion are outside this release. |
| F11 | Run the same durability, failure and contention checks on SQL Server, PostgreSQL, MySQL, SQLite and MongoDB. Count three objects per catalog with processing on and off. |
| F12 | Restore a clean console consumer from packed artifacts. Verify typed DI, logging in both modes, compact dependencies, README links and a real private object store. |

## Processing and logging

Scan at finalization when enabled. An infected result prevents publication. During outage or an indeterminate verdict, persist Unscanned and its due time. Recovery reads and verifies the exact active bytes, then checks the slot fingerprint and lease before applying the verdict. Infected representations block subsequent streams and signing. Previously issued provider links last until their expiry. Configure the scanner consistently for all workers sharing a catalog.

Optimization runs inline after original validation. Registered per-format optimizers receive bounded inputs and a timeout. Configure input size, parallelism and minimum savings. Publish whichever verified representation passes selection, and scan the exact selected bytes.

Use the host's structured `ILogger<T>` for one read log and mutation entry and completion. Disable FilePorter logging with `EnableLogging(false)`. File IDs and session IDs may appear in logs. Credentials, hashes, tokens, signed URLs and content are excluded.