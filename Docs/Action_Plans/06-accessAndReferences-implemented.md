# 06 — Implement reads, access, attachments and deletion

## Objective

Provide predictable access through stable file IDs while protecting attachments and shared bytes during deletion.

## Scope and affected areas

File facade, DTO mappers, authorization hooks, storage read path, reference services and optional ASP.NET Core endpoints.

## Implementation steps

1. Define host-supplied authorization for ordinary and trusted operations, with optional user/tenant/workspace scope. Apply it consistently to reads, bulk operations, metadata, hash/key queries and URL issuance. Keep the public contract free of application-specific roles.
2. Expose single/batch and by-entity metadata, pending/status filters, existence checks, streaming reads and expiring download links. Preserve the active version’s name, MIME type and length. Validate availability and actual stored length before opening a stream.
3. Implement single closed, open-ended and suffix byte ranges. Cover 200/206/416, Content-Range, Accept-Ranges, content disposition, private caching and cancellation. Document the full-body fallback for multiple ranges or If-Range. Dispose storage responses with the returned stream.
4. Stage attach, detach and replace-set operations in the caller’s transaction. Support bulk ID/entity deletion, reference protection, workspace transfer/removal, privileged idempotent removal and grace-period cleanup. Fence the last-reference and cleanup race.
5. Expose web bindings through the optional HTTP integration. Document request wrappers, parameter sources, stable error codes, summaries, descriptions and response metadata. Map responses with entity-specific extensions.

## Acceptance criteria

- [ ] An authorized caller can range-read the same logical ID after replacement. Unauthorized callers cannot infer another scope’s file through hash or bulk queries.
- [ ] Commit, rollback, replay and cleanup races preserve both attachment and shared-blob invariants.
- [ ] The controller and direct SDK paths agree on access, content state and errors.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 03/04 and 05 for full provider coverage.

## Deviations

First-party catalogs index owner-scope cursor pages. Additional filters are evaluated within those pages, including host authorization per file. The HTTP integration leaves authentication and actor mapping to the host. A host serializes changes to one record's replacement set through its own concurrency controls. See [the access and transaction guide](../file-access.md).