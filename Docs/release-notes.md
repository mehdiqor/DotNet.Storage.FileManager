# Compact release and verification

The compact catalog is a fresh-install release. Hosts replacing the preview SDK need a new catalog prefix and their own data migration process. FilePorter exposes `IFileService` and typed DI. Business attachments, events and migrations across object stores belong to the host. A host that needs HTTP endpoints implements its own routing and response mapping.

## Assembly and namespace names

Adapter assemblies now use the same `FilePorter.*` names as their NuGet packages. Rebuild consumers of earlier previews with `FilePorter.Common` for SDK registration, `FilePorter.Application.Contracts` for DTOs, and the selected adapter namespaces listed in [provider setup](providers.md). Update direct assembly references to the new adapter filenames.

## Local verification

```sh
dotnet test FilePorter.sln
dotnet pack FilePorter.sln -c Release -o /tmp/fileporter-feed
python3 Scripts/inspect-packages.py /tmp/fileporter-feed
Scripts/verify-adoption.sh /tmp/fileporter-feed http://localhost:9000 access-key secret-key
```

The test suite always runs SQLite. Provide dedicated test endpoints through `FILEPORTER_TEST_POSTGRESQL`, `FILEPORTER_TEST_MYSQL`, `FILEPORTER_TEST_SQLSERVER` and `FILEPORTER_TEST_MONGODB` to run the same conformance cases on the other engines. MongoDB needs a replica set. The tests create uniquely prefixed temporary catalogs and clean them up afterward. These variables configure tests only.

The adoption script builds an isolated console consumer from packed NuGet packages and exercises SQLite and an S3-compatible test store. It creates a private test bucket. Use a disposable storage deployment with permissions for bucket creation and object cleanup.