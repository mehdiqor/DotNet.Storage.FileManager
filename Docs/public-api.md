# FileManager 2.0 preview API baseline

The SDK targets .NET 10. Present-day file workflows live in the optional compatibility package while the provider-neutral persistence and replacement workflows are introduced. This records the API at the package split.

| Legacy entry point or data | SDK entry point or representation |
| --- | --- |
| `UploadFileAsync` | `IFileManager.UploadAsync` returns a `FileInfoRes` snapshot instead of the mutable EF entity. |
| `GeneratePresignedUploadUrlAsync` | `GetUploadLinkAsync` returns a `Uri`. Stable upload-session IDs and explicit completion are planned in 05. |
| `DownloadFileAsync`, `GeneratePresignedDownloadUrlAsync` | `OpenReadAsync`, `GetReadLinkAsync`. Resolve a key to a file ID before opening it. Dispose streams when finished. |
| ID, key, digest and status queries | `FindAsync`, `FindByKeyAsync`, `FindByHashAsync`, `ListByStatusAsync`. Test existence by checking for a match. |
| `DeleteFileAsync`, `DeleteFilesAsync` | `DeleteAsync`, `DeleteManyAsync`. A bulk operation can partially succeed. |
| Provider selection and health | Install the storage package and configure it with its registration extension. The storage port exposes `HealthAsync`. |
| Legacy metadata | The compatibility schema retains the ID, path, key, name, size, content type, provider, digest, lifecycle state, UTC timestamps and rejection reason. The public snapshot exposes the common fields. |
| Validation callbacks and domain events | The compatibility package retains its validation callback and optional `IEventPublisher`. Plans 05 and 07 define their replacements. |

The old namespace and configuration-based registration remain in `FileManager.Legacy`. Install that package to keep using the old API. Core contains application contracts and portable models. S3, MinIO, SeaweedFS and ClamAV are separately installable. Hosting frameworks stay in the host. An optional HTTP integration belongs with the access and range work in 06.

## Consumer journey

Install `FileManager` and the selected adapters. Configure them in host DI and resolve services in a scope. Authorize the requested action before use. Upload takes the stream at its current position with the declared length. Compatibility storage adapters vary in input stream ownership. Await each operation and provide the host cancellation token. Read returns a stream to dispose and signed links return a URI. Compatibility errors include missing files, unavailable files, duplicate digests and storage errors. Cancellation does not undo a write already committed.

The target lifecycle is upload, attach the returned ID inside the host record transaction, authorize a range read, and detach or delete. In this preview, the compatibility facade supports upload, whole-stream read and deletion. Transactional attachments and range reads become consumer workflows in plans 03 and 06.

## Local packages and example

Run `dotnet pack FileManager.sln -c Release -o /tmp/filemanager-packages`. Use that directory as a package source alongside NuGet.org. The sample host uses `FileManager.Storage.S3`. Set options with the `FileManager__S3__` environment-variable prefix for Docker Compose. The sample exposes process and bucket health endpoints. The host supplies the endpoint, credentials and bucket.