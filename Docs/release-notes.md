# 2.0.0-preview.2

The public NuGet family uses the `FilePorter` prefix. Assemblies and C# namespaces retain their `FileManager` names. Update local preview package references to the `FilePorter` family.

This preview adds streamed creation and replacement for main and thumbnail content, direct session status and cancellation, and typed S3 configuration. The media worker supports opt-in automatic processing and purpose-specific conversion. Transactional attachment fencing prevents independently committed replacement sets from merging. Indexed metadata queries support status, references, storage keys, digests and batch IDs.

Run the relational schema migration to version 6 or MongoDB migration to version 3 before serving traffic. The migrations retain logical IDs and backfill the new lookup indexes from stored records. Keep storage locations registered while older representations or staging sessions remain reachable.

For a new host, see [public API](public-api.md), [operations](operations.md) and [historical import](historical-import.md). Packages include MIT metadata, the license text, XML documentation, repository provenance, and a separate symbol package. This is a local release candidate.