# Implement a metadata adapter

Reference `FilePorter`, implement `IMetadataStore`, and register the scoped implementation with `files.UseMetadata<T>()`. Resolve host-owned clients from DI. See the [persistence contract](persistence-contract.md) and the [shared assertions](../Tests/Persistence/MetadataConformance.cs).

- Establish the schema explicitly and enforce unique scoped upload keys, physical locations, operation IDs and event IDs as applicable.
- Read a consistent snapshot, apply conditional writes, and persist the journal and enabled events in the same commit.
- Verify competing upload claims, lost updates, matching and changed replays, ordinal pagination, lease recovery, and a cleanup racing against an attach.
- Advertise capabilities through the port. If supporting host transactions, validate the exact connection or client and test shared rollback and commit.
- Run the assertions against the real production engine and topology before publishing a support matrix.

Implement `FenceReferenceAsync` for native transactions so attach, detach and replace operations serialize on the same owner and host slot. Confirm that a rolled-back fence leaves the host and files unchanged. Implement set-based reads for `FindManyAsync` and indexed keyset lookup for `ListMatchingAsync` to qualify the provider for larger catalogs. Maintain lookup keys in the transaction that updates file metadata and include a migration for existing rows.