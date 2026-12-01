# 05 — Implement object storage and both upload paths

## Objective

Support streamed uploads and expiring direct upload sessions for main content and thumbnails. Preserve file IDs across retries and content replacement.

## Scope and affected areas

Object storage ports and adapters, upload sessions, validators, format catalog, reconciliation and deduplication.

## Implementation steps

1. Implement provider-specific streaming, metadata, health, bucket setup, list, copy, delete/batch, range reads and expiring URL capabilities. Cover S3, MinIO, SeaweedFS filer and its S3 gateway. Fail explicitly if a private URL cannot be issued.
2. Implement configurable purpose/type limits, allowed formats and signature checks. Preserve original name and title separately from generated storage keys. Separate maximum bytes, exact declared bytes and observed length. Bound non-seekable input with streaming hash and quota-limited temporary spooling.
3. Implement caller-scoped idempotent stream uploads. Persist the request fingerprint, claim and cleanup intent. Replay an identical result, report conflicts for changed requests and recover expired leases. Confirm length and hash before publishing a representation.
4. Create independent upload targets for main and thumbnail bytes. Support trusted callers, metadata-only edits and selective replacement. Bind completion to expected object version, purpose and expiry. Unify explicit completion, authenticated storage notifications and reconciliation for missed callbacks.
5. Compare caller-declared digests against server-verified bytes. Deduplicate within permitted provider, scope, policy, digest and size boundaries. Give separate files independent IDs and authorization; remove a blob only after its final eligible reference.

## Acceptance criteria

- [ ] Malformed, empty, too-large, cancelled and checksum-mismatched uploads leave no readable partial content.
- [ ] Concurrent replays, duplicate notifications, thumbnail-first completion and a restart between storage and database writes converge safely.
- [ ] A non-seekable large upload uses bounded memory. Private URL tests verify actual expiry and access guarantees per provider.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 02 and a working database adapter. Run the finished behavior against 03 and 04.

## Deviations

MinIO and the SeaweedFS S3 gateway share the S3 protocol implementation. The filer implements server-side streaming and rejects private signing. The test matrix covers MinIO and SeaweedFS on real local services with SQLite and MongoDB. AWS S3 is exercised through the same protocol adapter but has no AWS account fixture. See [the storage and upload guide](../storage-uploads.md).