# 02 — Design provider contracts and host DI

## Objective

Make metadata persistence replaceable independently of object storage. Define the semantics that both SQL and document stores must pass.

## Scope and affected areas

Core persistence ports, registration extensions, options, provider conformance suite and host transaction bridge.

## Implementation steps

1. Define persistence operations around use cases: claim upload, attach verified blob, add/remove host reference, switch representation, claim/release work and append committed events. Specify compare-and-set versions, atomicity, idempotency, stable pagination and UTC timestamps.
2. Represent logical files, immutable blob versions, upload sessions, references, work items and optional delivery records. Define uniqueness boundaries, index needs, retention and upgrade versioning. Keep ORM types and query expressions inside adapters.
3. Design AddFileManager with provider extension methods, host-owned configuration and optional existing clients/contexts. Support exactly one metadata store per configured SDK instance and independent object-storage selection. Validate missing/conflicting registrations with actionable configuration errors.
4. Define capability discovery and an explicit transaction entry point in the appropriate provider package. The host begins, commits and rolls back. Keep file bytes outside the database transaction. Reject incompatible sessions before staging writes.
5. Write a reusable conformance suite from source.md. Include lost updates, competing claims, replay after an unknown commit result, concurrent cleanup versus attach, and custom-provider registration. Define indexes and side effects expected per case.

## Acceptance criteria

- [ ] A sample third-party adapter builds using public ports without modifying the core or a central provider enum.
- [ ] The same conformance assertions run through DI for relational and document metadata stores.
- [ ] The host can declare a database independently of its storage provider and event preferences.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 01. Isolate native transaction types in provider extensions. Do not promise atomic writes across independent databases.

## Deviations

The portable transition rules and reusable conformance checks run against an independent, in-memory snapshot adapter. The relational adapters execute the same checks in plan 03, and durable MongoDB verification belongs to plan 04. Native transaction entry points belong to those adapter packages. See [the persistence contract](../persistence-contract.md).