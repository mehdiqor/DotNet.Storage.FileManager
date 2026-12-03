# Working with files

Resolve a scoped `IFileService` for operations. Pass the authenticated actor's subject and owner scope on each call. Configure an `IFileAccessPolicy` to decide which actions that identity can take.

| Operations | Behavior |
| --- | --- |
| `UploadAsync`, `ReplaceStreamsAsync` | Read caller-owned streams, validate the original, save and verify bytes, then publish. Supply the original key and declarations for a retry. Replacement can update either main or thumbnail. |
| `BeginAsync`, `BeginReplacementAsync` | Return staging PUT URLs and target IDs on stores that support private links. Use the declared media type on the PUT. |
| `GetSessionAsync`, `CancelSessionAsync`, `CompleteAsync` | Poll progress, stop unfinished targets or explicitly finalize the exact staged object version for a target. Supply the version ID from a versioned store when available. |
| `GetAsync`, `ListAsync` | Read metadata and page by owner scope. Pass the returned cursor to the next call. |
| `OpenAsync`, `GetLinkAsync` | Read a full stream, an inclusive byte range, or an expiring provider-issued download URL. Dispose the returned download response. |
| `DeleteAsync`, `CleanupAsync` | Hide one file and retire its bytes after the link grace period. Run cleanup periodically with an authorized actor for each maintained scope and a bounded limit. |

Each file retains the active main and optional thumbnail. Existing targets stay active when replacement changes a different slot. Upload retries are scoped to actor, owner and operation identity. Reuse a key with identical input until the session expires. After expiry and before cleanup the same key returns expiry. A key can start a fresh upload once its session is purged. Competing finalizers may return the committed result or `FileError.Conflict`. Retry conflicts with the original session and target.

The host owns attachment tables, counters, ordering and outbox delivery. It stores the returned ID in its own transaction and checks retained references before asking FilePorter to delete. Authorized management code should account for partial success if the host transaction fails after an upload. FilePorter errors expose symbolic `FileError` codes for the host to map to its own responses.