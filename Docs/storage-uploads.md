# Object storage and uploads

Use `UseS3` for AWS S3 or the SeaweedFS S3 gateway, `UseMinIo` for MinIO, and `UseSeaweedFs` for the private filer API. Provision the bucket explicitly with `IObjectStorage.EnsureBucketAsync` when needed. For the filer, keep the endpoint private and use SDK streaming. The filer adapter rejects private signing with `PrivateLinksUnsupported`. The S3 gateway must require AWS-style credentials and deny anonymous access. [SeaweedFS filer API](https://github.com/seaweedfs/seaweedfs/blob/master/REST_API.md) · [SeaweedFS gateway credentials](https://github.com/seaweedfs/seaweedfs/blob/master/weed/command/s3.go)

Configure a host authorization policy and purpose-specific maximum lengths and allowed media types in `ConfigureUploads`. Enable verified reuse per purpose when allowed. Formats with a signature include PDF, PNG, JPEG, GIF, WebP and MP4. Allowing `application/octet-stream` opts into arbitrary binary data. Signature checks identify the declared format; deep validation and malware scanning are independent workflows. Assign a stable `StoreIdentity` when the endpoint may change or multiple adapters can reach the same namespace.

Resolve `IFileUploads` from the SDK scope. For stream uploads, the SDK incrementally validates and hashes bytes into a temporary file with a per-process quota and private permissions, then verifies stored bytes before publishing. The caller retains stream ownership. Replay with the same actor, scope, key, and content to recover the original file ID. Reuse creates a separate file ID and pins the same physical object under a content anchor scoped by owner, storage, purpose, type, SHA-256 and length.

For direct uploads, `BeginAsync` returns the file and session IDs, expiry and independent staging targets. Use each signed URL once or retry the same target before expiry. Supply its exact advertised Content-Type and retain the object version or ETag for completion when available. `CompleteAsync` checks the target binding, current metadata and fetched bytes. `AcceptNotificationAsync` uses that same path and assumes the host authenticated the notification source before invoking it with an authorized actor. `ReconcileAsync` polls unresolved targets and deletes staging objects after expiry plus a one-minute grace. Pass its cursor to continue scanning. A thumbnail may complete before the main file. A replacement has a new session ID and can independently replace main content or the thumbnail. A published object uses a different key from the signed staging target.

File-backed SQLite storage fixtures cover concurrent replays, malformed input, download ranges, restart between direct PUT and completion, and private-link expiry on MinIO and a real authenticated SeaweedFS gateway. Set `FILEMANAGER_TEST_MINIO`, `FILEMANAGER_TEST_FILER` and `FILEMANAGER_TEST_S3_GATEWAY` to run these fixtures. Use disposable storage with the fixture credentials. AWS S3 itself requires an independently provisioned account and is not included in the Docker fixture.

### Streaming and storage capabilities

Call `UploadRepresentationsAsync` to submit a main stream and optional thumbnail. Call `ReplaceStreamsAsync` to replace either or both representations with the same logical file ID. Reuse the same replacement session ID and exact bytes when retrying. Each representation publishes independently. A thumbnail may carry its own name and title. The caller retains stream ownership. For a presigned session, use `GetSessionAsync` to read status and `CancelSessionAsync` to stop unfinished publication. Abandoned writes through previously issued links are dealt with after provider expiry.

| Storage adapter | Ordinary streaming | Presigned read and write |
| --- | --- | --- |
| S3 | Yes | Yes |
| MinIO | Yes | Yes |
| SeaweedFS filer | Yes | Unsupported |
| SeaweedFS S3 gateway via the S3 adapter | Yes | Yes with gateway authentication and private buckets |

`IObjectStorage.SupportsPrivateLinks` describes the configured backend. Unsupported signing produces the stable `PrivateLinksUnsupported` error.