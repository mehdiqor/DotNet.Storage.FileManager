# 04 — Implement MongoDB and prove provider extensibility

## Objective

Deliver equivalent metadata semantics through the MongoDB .NET driver, with a documented path for another engine to join.

## Scope and affected areas

MongoDB adapter package, collection schemas, indexes, session extensions and provider certification fixtures.

## Implementation steps

1. Register the provider through host DI with an existing MongoClient and a host-selected database name or validated options. Reuse the client and scope sessions to each operation.
2. Design document boundaries, compound unique indexes and conditional version updates. Use separate bounded work and reference collections where arrays would grow without limit. Implement index/schema upgrades and resumable backfills.
3. Run multi-document writes requiring atomicity in a supported deployment. For a host-owned transaction, use the host's active session from the same client across host and file operations. Validate topology and required capabilities before serving writes. Document replica-set setup for local use.
4. Handle duplicate keys, transient transaction errors and uncertain commit outcomes using the driver’s transaction semantics and stable operation IDs. Keep storage writes and event callbacks outside retried transaction bodies.
5. Run the same fixture set as the relational adapters against a real replica set. Exercise process restart, index creation on existing data, aborted sessions and two workers competing for the same job. Publish a minimal third-party provider guide with a conformance checklist.

## Acceptance criteria

- [ ] MongoDB installation needs no EF Core package and accepts the host’s client through DI.
- [ ] Rollback removes both host and metadata changes. A retried transaction produces one logical file/reference and one durable work record.
- [ ] Unsupported standalone transaction settings produce a clear diagnostic before an atomic workflow begins.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 02 and can proceed alongside 03. [MongoDB driver transactions](https://www.mongodb.com/docs/drivers/csharp/current/crud/transactions/)

## Deviations

This is the first MongoDB catalog format, so there is no previous document format to backfill. The populated-catalog fixture rebuilds an index and repeats explicit migration. See [the MongoDB guide](../mongodb-provider.md) and [the third-party checklist](../custom-metadata-provider.md).