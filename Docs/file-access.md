# File access and host references

Resolve scoped `IFileManager` after registering a metadata and storage provider. Its `Uploads`, `Files`, `References` and `Maintenance` properties expose the SDK operations. Register a host implementation of `IFileAccessPolicy` with `UseAuthorization<T>()`. Map the authenticated host subject and current owner scope to `FileActor` at the trust boundary. The default policy denies access. Privileged operations use explicit permissions, including notification acceptance, maintenance and ownership transfer. The host can inspect the destination scope when approving a transfer.

Lookups authorize each returned file. Batch IDs omit unavailable matches and cross-scope lookups produce no match. First-party providers index cursor pages by owner scope. Status, entity, active digest and active key predicates are evaluated within that scope so per-file policy still applies. File metadata describes the stable logical ID and active version. A read verifies the expected object size and ETag, and uses the verified object version when the bucket supports versioning. The caller disposes `FileDownload`.

## Transactional references

Begin a transaction on the host's registered connection or MongoDB client. Bind the SDK store with relational `Enlist(transaction)` or MongoDB `await EnlistAsync(session)`. Pass the bound store to `References.AttachAsync`, `DetachAsync`, or `ReplaceAsync` before committing the host record. `DeleteByEntityAsync` uses that same transaction to detach every matching slot and schedule unreferenced files. The host must roll back on failure. Serialize competing replacement sets for the same host record with the host record's native lock or concurrency token. Store operations fence concurrent writes to each file using its revision.

```csharp
await using var transaction = await connection.BeginTransactionAsync(ct);
var staged = relationalMetadata.Enlist(transaction);
await SaveHostRecordAsync(connection, transaction, ct);
await files.References.ReplaceAsync(staged, actor,
    new HostReference("invoice", invoiceId, "attachment"), selectedFileIds, ct);
await transaction.CommitAsync(ct);
```

Deletion hides the logical file and durably schedules cleanup. A live host reference protects the file. The worker claims a fenced lease before removing bytes. It releases a file's content pins and collects shared bytes only when the content anchor has no remaining pins. Grace covers previously issued download URLs and any direct-upload targets that can still receive bytes. Run `Maintenance.CleanupAsync` periodically with an authorized actor for the scope, following its cursor. Run `Uploads.ReconcileAsync` to poll unfinished uploads. Scope removal and transfer use independent per-file operations and return cursor pages. Transfer requires destination approval and an unreferenced available file with no unfinished targets. An already issued signed URL remains usable until its expiry.

## ASP.NET Core integration

Install `FilePorter.AspNetCore` in the host, register `AddControllers().AddFileManagerHttp<ActorResolver>()`, and map the controllers after configuring authentication and authorization. Implement `IFileHttpActor` using authenticated principal information. The controller applies the same SDK policy and error codes. Its routes are under `/files`. Batch lookup and deletion use JSON objects containing `fileIds`. Direct completion accepts a JSON object with optional `expectedVersion`.

Downloads support one closed, open-ended, or suffix byte range. A valid multi-range request or any request with `If-Range` receives the full body. An unsatisfiable or malformed single range produces HTTP 416 and `Content-Range: bytes */length`. The response advertises `Accept-Ranges: bytes`, uses private no-store caching, and supplies an attachment filename encoded for HTTP. The controller disposes provider responses and propagates request cancellation to storage while streaming.

Tests cover native transaction commit and rollback, concurrent attachment versus cleanup, last-reference collection, replay after interrupted storage writes, ownership transfer, authorized range reads after selective replacement, and matching SDK and HTTP results.

File metadata can contain a host-provided content URL. The HTTP adapter uses ASP.NET Core routing and the current request path base. A console host can supply `IFileLinkResolver` when it has its own URL scheme. Download links issued by `GetLinkAsync` use the active representation and the provider's signing capability.

Use the `ReplaceAsync` overload with `scheduleDetachedDeletion: true` to schedule cleanup of detached files without other host references. The caller must have delete permission for each affected file.