# Working with files

Resolve a scoped `IFileService` from `FilePorter.Application.Interfaces` for operations. Request and response types are in `FilePorter.Application.Contracts`. Pass the authenticated actor's subject and owner scope on each call. Configure an `IFileAccessPolicy` to decide which actions that identity can take.

| Operations | Behavior |
| --- | --- |
| `UploadAsync`, `ReplaceStreamsAsync` | Read caller-owned streams, validate the original, save and verify bytes, then publish. Supply the original key and declarations for a retry. Replacement can update either main or thumbnail. |
| `BeginAsync`, `BeginReplacementAsync` | Return staging PUT URLs and target IDs on stores that support private links. Use the declared media type on the PUT. |
| `GetSessionAsync`, `CancelSessionAsync`, `CompleteAsync` | Poll progress, stop unfinished targets or explicitly finalize the exact staged object version for a target. Supply the version ID from a versioned store when available. |
| `GetAsync`, `ListAsync` | Read metadata and page by owner scope. Pass the returned cursor to the next call. |
| `OpenAsync`, `GetLinkAsync` | Read a full stream, an inclusive byte range, or an expiring provider-issued download URL. Dispose the returned download response. |
| `DeleteAsync`, `CleanupAsync` | Hide one file and retire its bytes after the link grace period. Run cleanup periodically with an authorized actor for each maintained scope and a bounded limit. |

Each file retains the active main and optional thumbnail. Existing targets stay active when replacement changes a different slot. Upload retries are scoped to actor, owner and operation identity. Reuse a key with identical input until the session expires. After expiry and before cleanup the same key returns expiry. A key can start a fresh upload once its session is purged. Competing finalizers may return the committed result or `FileError.Conflict`. Retry conflicts with the original session and target.

The host owns attachment tables, counters, ordering and outbox delivery. It stores the returned ID in its own transaction and checks retained references before asking FilePorter to delete. Authorized management code should account for partial success if the host transaction fails after an upload.

## Handling FilePorter errors

Use `FilePorter.Domain.Exceptions.FilePorterException` to catch errors reported by the core package or its adapters. Use the stable `Code` property to decide how to respond or localize the error.

| Exception | When to handle it |
| --- | --- |
| `FileOperationException` | File access, input validation, upload conflicts and other operation failures. For `FileError.InvalidRange`, `ResourceLength` can help the host form a range response. |
| `FilePorterConfigurationException` | Invalid registration, connection strings or provider settings. `ParamName` identifies the affected input when available. |
| `FilePorterCatalogException` | A legacy prefix, unsupported catalog version or topology, or invalid persisted catalog data. |
| `FilePorterProviderException` | A metadata or storage failure. Use `MetadataProviderFailure` or `StorageProviderFailure` to identify the source and `InnerException` for the original driver error. |

For example, a host can use this mapping inside its HTTP exception handler.

```csharp
using FilePorter.Domain.Exceptions;

static int? GetFilePorterStatus(Exception exception) =>
    exception is FilePorterException error
        ? error.Code switch
        {
            FileError.NotFound => 404,
            FileError.Forbidden => 403,
            FileError.Conflict => 409,
            FileError.Expired => 410,
            FileError.TooLarge => 413,
            FileError.UnsupportedFormat => 415,
            FileError.InvalidRange => 416,
            FileError.PrivateLinksUnsupported => 501,
            FileError.Unavailable or FileError.MetadataProviderFailure or FileError.StorageProviderFailure => 503,
            FileError.InvalidRequest or FileError.InvalidUpload or FileError.LengthMismatch
                or FileError.DigestMismatch or FileError.SignatureMismatch => 400,
            _ => 500
        }
        : null;
```

A matching `catch (FilePorterException error)` also handles these types in a console or worker. Use `error.Code` for the public response and treat `Message` and `InnerException` as diagnostic details.

The file service, catalog initialization and download streams apply provider error handling, including failures during streaming and response disposal. A failure already classified as a `FilePorterException` keeps its original type and code. `OperationCanceledException` passes through with its original type and token. Errors from host callbacks outside provider calls keep their original types.