Reduce FilePorter’s database footprint from nine objects to at most three tables or collections per metadata adapter. Simplify the features and code that drive the schema so a host can adopt and operate the package with less work.

# In scope

- Count all FilePorter-managed database objects used by the proposed package, including migration history.

- Identify the feature and correctness guarantee behind each current object. Decide which capabilities the SDK should keep, simplify, or delegate to the host.

- Design the compact catalog, slim public API, fresh installation path, provider conformance tests, and NuGet adoption examples.

# Decisions

**The host owns its file relationships.** FilePorter returns a scoped logical file ID. Hosts record it with the invoice, product, or other business record in their own transaction and are responsible for checking retained references before asking FilePorter to delete bytes. Remove SDK attach, detach, atomic attachment replacement, reverse reference queries, and native transaction enlistment used for attachments. The new schema has no reference slots or attachment data. FilePorter still checks file scope and permission on reads and deletes.

**Allow authorized streaming during a scanner outage and rescan automatically after recovery.** Keep the verified active representation marked `Unscanned`. The current signed-download rule remains in effect for unscanned bytes. A clean verdict enables normal access. An infected verdict blocks subsequent streams and signing for the affected representation.

Proposed implementation. Keep the retry time, attempt count, lease token and lease expiry with each active representation. Use a single scan worker and an indexed query for work due. Claim by conditional update. Apply a verdict only if the lease and representation fingerprint still match. This protects replacements and deletes from stale scan results and keeps the persistent scan state bounded by the main and thumbnail slots.

Verify outage then restart and recovery, range and full streaming while unscanned, signed-link refusal while unscanned, clean and infected outcomes, two workers racing, lease expiry after interruption, and replacement or deletion while a scan runs. Verify the schema count with scanning enabled.

**Run optional media optimization during upload finalization.** Both streamed and presigned uploads validate the original against caller declarations first. Apply the registered format optimizer within explicit resource limits. Keep the existing purpose-specific opt-in for format conversion. Verify and scan the exact bytes that will be served, then publish. If no suitable candidate is produced, continue with the verified original. Remove the automatic optimization worker, scheduled optimization API, and optimization leases.

Verify original validation precedes transformation, default format preservation, purpose-specific JPEG-to-WebP conversion, original fallback when a candidate fails validation or savings, and consistent metadata, digest, and scan verdict for the published bytes. Test cancellation and retries through both upload paths.

# Proposed schema

| Object | Purpose |
| - | - |
| `files` | One row or document per file, with owner, purpose, lifecycle state, revision, current main and optional thumbnail. Keep the current scan verdict and bounded retry state for each slot. Index scoped listing and due scans. |
| `upload_sessions` | One bounded upload or replacement operation. Keep its file ID, actor-scoped retry key, input fingerprint, expiry, target state, replay result, and temporary cleanup pointers. Index identity and due cleanup. |
| `schema_migrations` | One schema version record or a short version history for the compact schema, created with the other objects and counted toward the cap. |

**Public entry point.** Expose one file management service interface, `IFileService`. It covers stream upload and replacement, presigned session creation, status, cancellation and completion, metadata reads and scoped listing, streamed and ranged downloads, signed downloads on capable providers, deletion, and bounded cleanup. The host invokes cleanup for expired staging, retired bytes, and requested deletions. The scan recovery worker runs when the host enables it.

**Publication and cleanup.** A presigned client uploads to staging. FilePorter opens the exact staged object version for verification, saves the verified bytes under an SDK-owned immutable key, and conditionally updates the file pointer and session result. Record final attempt and cleanup pointers before writing objects. Recheck the file and session after a lost response. Keep prior content through the maximum signed-link lifetime after replacement or deletion. Purge expired session rows only after referenced cleanup completes. Keep retries and retirement bounded with an expiry window and limits on concurrent work per file.

# Proposed feature cuts

| Existing state | Plan for the compact release |
| - | - |
| SQL `files`, `blobs`; MongoDB `files`, `versions` | Keep current main and optional thumbnail on the file. Drop shared-content deduplication, anchors and representation history. Give each uploaded representation its own SDK-controlled object key. |
| SQL and MongoDB `operations` | Keep upload retries in `upload_sessions` for a documented window. Drop the general command replay journal. |
| SQL `scopes`, `lookups` | Use direct indexes for owner and state. Drop reverse-reference, storage-key and digest search APIs. Keep SHA-256 verification. |
| SQL and MongoDB `reference_slots`; MongoDB `references` | Move all business attachment records, ordering, replacement and reference retention rules to the host. |
| SQL and MongoDB `events`, `event_positions` | Remove the SDK outbox, subscribers, replay workers and checkpoint state. The host can emit its own events after successful operations. |
| MongoDB `work`; SQL work stored on file snapshots | Keep scan retry fields on active representations and bounded cleanup pointers on files or sessions. Remove generalized work commands, optimization leases and schedulers. |
| SQL `migrations`; MongoDB `schema` | One small schema history object for the new installation. |

Remove built-in cross-storage migration, inventory sweeps beyond upload and delete cleanup, bulk owner transfer, and historical import. Use explicit presigned completion as the supported publish path. Keep session status and cancellation. Drop storage callback ingestion and automatic upload finalization. Retain the existing supported providers and opt-in scanner and optimizer where the compact contract applies.

# Package design

## One service contract

Register the internal `FileService` implementation as `IFileService`. Place the contract under `Src/Application/Interfaces`, the implementation under `Src/Application/Services`, and its request and response DTOs under `Src/Application/Contracts`. Replace the current `IFileManager` facade and its nested upload, read, and maintenance entry points. Keep supporting services internal when callers can complete the operation through `IFileService`. Public builder options, request and response types, and necessary provider extension points support this contract.

Remove the ASP.NET Core adapter project, sample web API, controllers, routes, HTTP actor resolver, OpenAPI declarations, and HTTP-specific payloads. Remove their packaging and solution references. Accept C# types such as `Stream` and return file content and metadata for hosts to consume. A host that needs HTTP creates its own endpoints and handles HTTP response mapping. Provider-issued presigned URLs remain part of the service contract.

## Code-first dependency injection

Use a typed fluent builder as the package setup path. It selects the metadata and object storage providers and configures upload policies, optional scanning, optional optimization, and logging. Take required values as typed arguments or through a client or factory supplied by the host. Validate the selected provider and its required settings when the host registers it. The package setup must work in an empty console application without environment variables, `appsettings.json`, or configuration-section binding. Accept already configured clients without resolving their settings inside FilePorter.

Illustrative API for the README quickstart:

```csharp
services.AddFilePorter(options => options
    .UseSqlite("Data Source=files.db")
    .UseS3(s3Client, bucketName: "private-files")
    .EnableLogging(false));
```

Expose an explicit builder switch to enable or disable FilePorter logs. When enabled, use the host's `ILogger<T>` and log a mutation at entry and after successful persistence, with one log for a read. Use structured placeholders and safe identifiers such as a file or session ID. Keep credentials, hashes, tokens, signed URLs, and file content out of logs. When disabled, FilePorter emits no logs and the host's logging configuration continues to apply to its own code. Verify both modes with a capture logger, including the scan worker when enabled.

## Solution layout and reference services

Reorganize the solution to match the [New Solution Structure in AGENTS.md](../AGENTS.md). Use `FilePorter.sln` and `Src/FilePorter.csproj`. Place entities, enums and exceptions in the corresponding `Domain` folders. Put validators, contracts, interfaces and service implementations in their `Application` folders. Put DI and response mapping extensions under `Framework/Extensions` and shared utilities under `Framework/Utilities`. Place provider work under `Infrastructure/Data`, `Infrastructure/Migrations`, `Infrastructure/Repositories` and `Infrastructure/Services`. Put scan recovery under `Infrastructure/BackgroundServices`. Keep optional provider projects independently installable. Place executable entry points under consumer samples and applicable standalone tools so the package itself is a class library. Create folders for roles the final solution uses.

Use both file services listed under [Sample File Manager Implementations in AGENTS.md](../AGENTS.md) as implementation references. Use Farmoon's streamed upload, ranged read, metadata and deletion flows as a guide to operation order and resource ownership. Use i4twins' presigned create, validation, and selective updates as a guide to session and thumbnail handling. Follow the repo conventions for entity factories, FluentValidation, repository queries, extension-based response mapping, and structured logging. Keep service methods easy to trace from authorization and validation through persistence and response mapping. Apply the compact release's host-owned attachments and code-first setup when the samples use application-specific behavior.

## Documentation through README

Make the root [README.md](../README.md) the entry point for package users. Include a short installation and code-first quickstart, one example that resolves `IFileService`, and links to the detailed guides. Keep all supplemental documentation, including the release plan if retained, under `Docs/`. Cover configuration, public operations, storage and metadata providers, scanning and optimization, logging, schema setup, and release verification from the README's links. Keep `AGENTS.md` at the root as repository guidance. Check local links and packed README references after moving or renaming files.

# Implementation sequence

1. Revise `Docs/source.md` for the compact release, map removed features to host-side equivalents, and define the single `IFileService` contract. Apply the solution layout in `AGENTS.md` and remove the shipped HTTP surface and its dependencies.

2. Implement the compact catalog and prove one stream upload, one presigned upload and one read with SQLite. Use explicit persistence operations for session claims, conditional publication, deletion and scan retry. Verify that every supported registration creates at most three database objects including schema history.

3. Route replacement, cleanup and retry through the same file and session state. Keep session records and retired object pointers bounded by expiry and the download link grace period. A retried upload with different input must conflict. Competing finalizers must return a single committed result or a documented conflict. Recheck before deleting bytes after an ambiguous commit.

4. Add inline optimization and slim scan recovery. Run the same failure and concurrency cases on SQL Server, PostgreSQL, MySQL, SQLite and MongoDB. Count database objects with optional features off and on.

5. Verify the typed builder works without environment variables or settings files. Test logging enabled and disabled, including scan recovery. Check that the packed SDK exposes the single file-management entry point and ships no HTTP adapter, routes, or ASP.NET Core runtime dependency.

6. Make `README.md` the starting point and move supplemental documentation under `Docs/`. Restore a fresh console consumer using only packed artifacts. Configure it through the builder, resolve `IFileService`, and verify upload, host-owned attachments, streamed and signed downloads, and deletion. Validate the README and packed documentation links.

- Update `Docs/source.md` and the relevant F01–F12 checks after the release scope is agreed. The current specification includes the capabilities this redesign proposes retiring.

**Fresh installations are sufficient.** Start the compact schema on an empty catalog. If the chosen prefix already contains a legacy catalog, report it before creating or mutating any FilePorter object. Exclude preview import, in-place schema contraction, and dual-schema support from this release.

Open product questions raised during the interview are settled. The schema and proposed feature cuts are ready for whole-plan review.