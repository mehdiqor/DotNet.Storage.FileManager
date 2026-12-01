# 01 — Define and package the public .NET 10 API

## Objective

Give an unfamiliar .NET developer a small, discoverable API usable from a console, web application or worker. Establish the dependency boundaries before porting features.

## Scope and affected areas

The solution, Src/FileManager.csproj, Tests/FileManager.Tests.csproj, Dockerfile, compose configuration and the package manifests.

## Implementation steps

1. Baseline the current public methods, events, options and stored metadata. Map stream and presigned upload/download, ID/key/hash/status queries, provider selection, delete/batch and health to the new contract. Document intentional breaking changes.
2. Retarget the library, fixtures and runnable samples to net10.0. Align dependencies by usage and verify their version compatibility. Replace the placeholder console test with discoverable tests. Correct the container example’s .NET 8 images, root project copy and obsolete application entry point against a real sample host.
3. Sketch a consumer journey from package install through DI, upload, attach, range-read and deletion. Review names, overloads, nullability, cancellation, stream ownership, result shapes and discoverability before freezing public contracts. Keep persistence, native tools, broker types and ASP.NET types out of those contracts.
4. Split by dependency boundary: one core SDK, separate database and storage adapters, and optional ASP.NET Core and processing integrations. Keep default registration small. Prefer one public entry point with grouped operations over exposing repositories or ORM entities.
5. Pack locally and install the packages into fresh console and web projects outside the solution. Record a public API baseline for later comparison.

## Acceptance criteria

- [ ] Both clean consumers compile and resolve their configured services from locally packed packages.
- [ ] The minimal consumer pulls no broker, database driver for an unselected engine, image tools or web framework through core.
- [ ] The public interface exposes documented async, error, disposal and cancellation behavior.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

First plan. Package IDs and method names in the specification are proposals until the public API review.

## Deviations

The existing runtime is packaged as FileManager.Legacy to preserve its configuration, schema and API. The new facade delegates to that runtime until its replacement workflows ship. The host sample provides the HTTP boundary and an optional reusable HTTP adapter is deferred to plan 06, which owns range handling. The package and API baseline is recorded in [public-api.md](../public-api.md).