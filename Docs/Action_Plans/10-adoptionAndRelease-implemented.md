# 10 — Prove independent adoption and prepare NuGet publication

## Objective

Show that an unrelated consumer can install the packages, choose providers, observe events optionally and migrate existing files using public contracts.

## Scope and affected areas

Standalone sample hosts, general migration guides, public provider matrix, NuGet assets and release checklist.

## Implementation steps

1. Build testable, vendor-neutral examples from clean .NET 10 projects. Include a minimal console host, an HTTP host with attachment transactions, and a worker that handles events. Demonstrate each supported metadata adapter in host DI using the same upload/read flow.
2. Write generic migration guides covering arbitrary historical metadata. Fixture A preserves an existing attachment ID, active bytes and host record. Fixture B preserves a thumbnail, shared bytes, ownership and historical validation/scan state. Include checksums, repeated runs, backups, rollback boundaries and unknown legacy verdicts.
3. Run the local conformance matrix for each advertised DB, storage capability and event mode. Include fresh/upgrade/rollback, large non-seekable uploads, range reads, concurrency, native tool availability, and cleanup under load. Record engine, driver and topology versions and benchmark baselines.
4. Review public names, discoverability, dependencies, diagnostics, XML docs, public API diff, SemVer and breaking-change notes. Select available package IDs and approved license; include package README, repository/source links, symbols, deterministic assemblies and release notes.
5. Pack release candidates, inspect nupkg contents and dependencies, and install from a local feed with no project references. Document the maintainer publication procedure, credential handling and verification from nuget.org for the authorized release.

## Acceptance criteria

- [ ] Someone unfamiliar with the reference implementations can install and configure the SDK using only its public documentation.
- [ ] Both historical examples run twice without changing IDs, relationships, bytes or access state. Provider support claims match the recorded local results.
- [ ] Release packages carry the intended metadata and dependency boundaries, and every advertised install command works in a clean host.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 01–09. Proposed release checks run locally in accordance with AGENTS.md. [NuGet package authoring](https://learn.microsoft.com/en-us/nuget/create-packages/package-authoring-best-practices)

## Deviations

The public NuGet family uses the repository-specific DotNet.Storage.FileManager prefix because the short ID is already in use. Preview artifacts and their package-only consumers were verified locally. See [the adoption matrix and maintainer procedure](../adoption-and-release.md).