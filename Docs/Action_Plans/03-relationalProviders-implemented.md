# 03 — Implement SQL Server, MySQL, PostgreSQL and SQLite

## Objective

Deliver four independently installable relational options with consistent behavior and host-owned transactions.

## Scope and affected areas

Relational model, provider-specific migrations, DI extensions and real database fixtures.

## Implementation steps

1. Select and verify each engine’s driver against the chosen .NET and EF Core versions. Verify MySQL independently of the existing Pomelo dependency. Pin the tested combination in the support matrix and isolate dialect-specific code.
2. Implement explicit host DI registration per engine. Accept host-provided configuration or an existing compatible context. Allow table/schema naming where supported. Document scoped lifetimes and ownership of connections.
3. Create provider-specific migrations for identities, versions, digests, references, leases, pending cleanup and optional event delivery. Document review/apply commands, backup and upgrade from a previous schema. Keep schema creation an explicit host operation.
4. Enlist SDK metadata in the host context or use the same connection and native database transaction. Stage writes without committing the caller's transaction. Put retry boundaries around the entire unit of work. Translate expected constraint and concurrency errors inside the adapter.
5. Run the common suite on actual SQL Server, MySQL, PostgreSQL and SQLite. Exercise collation and key length, timestamp precision, SQLite contention, unique conflicts, migration replay and cleanup races.

## Acceptance criteria

- [ ] Each provider passes fresh-install and populated upgrade fixtures with public DI registration.
- [ ] One host record plus one file reference commits or rolls back together on every advertised engine.
- [ ] A concurrent cleanup can never leave a committed host reference pointing to a deleted recording.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 02. Publish verified database and driver versions with measured limitations. [EF Core providers](https://learn.microsoft.com/en-us/ef/core/providers/) · [Transaction sharing](https://learn.microsoft.com/en-us/ef/core/saving/transactions#cross-context-transaction)

## Deviations

The four adapters use native ADO.NET drivers, including MySqlConnector without Pomelo. The host can still reuse an EF Core connection and transaction. The schema stores references, file versions and leases in a CAS snapshot, with relational uniqueness records for upload intents and physical blob locations and an optional committed event journal. Query-specific indexes for work scheduling and reads belong with those workflows. The populated upgrade fixture covers the new relational catalog from version 1 to 2. Generic historical import is covered in plan 10. See [the tested support matrix and migration guide](../relational-providers.md).