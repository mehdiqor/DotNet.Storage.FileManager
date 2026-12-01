# Metadata adapter contract

`AddFileManager(files => ...)` selects exactly one scoped metadata provider and one independent object store per service collection. A third party can implement `IMetadataStore` and register it with `files.UseMetadata<T>()`. Constructors can resolve existing host clients. Storage packages expose their own `Use...` methods. Configure optional event capture on the metadata adapter. The SDK registers no delivery worker through this method.

## Atomicity and replay

| operation | atomic state change |
| --- | --- |
| Claim upload | Allocate a logical file at revision 1. Its ordinal owner scope and idempotency key pair is unique across the store. |
| Attach verified blob | Select an immutable version for a pending, unexpired upload. The caller verifies bytes outside the metadata transaction. |
| Add or remove a reference | Change the set of host references for an available file. Reference identity is the ordinal tuple of kind, record ID and slot within that file. |
| Switch representation | Append a verified version and select it while retaining earlier versions. A version ID is unique within each file. A store/key pair is reserved globally across files, including after deletion, until shared content retention is implemented. |
| Schedule, claim or release work | Claim using a unique lease ID and UTC expiry. A stale or expired lease cannot release or finish work. |
| Cleanup | Claim only when no references or other live leases remain. Once deleting, the file cannot be attached. Retrying cleanup does not reopen it. Completion clears work and preserves the tombstone. |
| Capture event | When enabled, append the supplied event with the change and operation journal in the same commit. Event IDs are unique. A replay neither applies a new revision nor captures a second event. |

Every successful intent increments the revision exactly once. A missing, stale or blocked intent leaves all records unchanged. Store an operation ID and versioned fingerprint for each successful intent in the same transaction. If a call is interrupted, replay identical data with the same ID. A changed intent using the same operation ID conflicts. Scope and key use ordinal semantics even on case-insensitive databases. Use the canonical key and fingerprint helpers in `MetadataTransitions`. Commands, uploads, verification times and lease boundaries use UTC. File IDs page in ascending canonical order using an exclusive cursor, with no offset pagination.

## Durable records and indexes

Index the primary file ID and revision for compare-and-set. Enforce uniqueness on the scoped upload key, physical blob location, operation ID and event ID. Logical versions using a pinned content anchor reference its location. The anchor holds the unique physical reservation until last-pin cleanup. A relational or document adapter can store immutable child values alongside their parent if it can atomically read and update the snapshot. Index planned background and lookup access paths by due UTC time and lease, and by digest within owner scope when those queries are introduced. A lease is an ownership fence, not authority to delete bytes shared across files. The reusable test cases cover competing claims, lost updates, replay after commit, stable pagination and cleanup versus reference creation.

Use explicit provider schema versions and forward-only migrations. Until a retention policy is introduced, preserve tombstones, earlier versions, upload claims and replay journal records. Never drop replay history while a host could still retry the associated intent. The current snapshot is not the event journal.

A host transaction requires an adapter-specific entry point accepting a compatible native transaction on the same connection or session. It must reject incompatible sessions before staging changes. Expose bound adapters with `IsEnlisted` so SDK reference operations can require a host transaction. The host owns begin, commit and rollback. A retry of a host transaction repeats the whole unit of work. Metadata writes and event capture may be atomic with host records on that transaction. Object writes, other databases and event transport remain outside it.