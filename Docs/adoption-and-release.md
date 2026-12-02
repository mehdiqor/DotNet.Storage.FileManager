# Adopt and verify the preview

Use the `FilePorter` package family. Install a metadata and storage adapter. Add optional HTTP, scanner, or media packages according to the host's needs. The sample projects under [Samples/Adoption](../Samples/Adoption) use only package references.

```sh
dotnet pack FileManager.sln -c Release -o /tmp/filemanager-feed -warnaserror -p:WarnOnPackingNonPackableProject=false
python3 Scripts/inspect-packages.py /tmp/filemanager-feed
bash Scripts/verify-adoption.sh /tmp/filemanager-feed
```

Set `FM_S3_URL`, `FM_S3_BUCKET`, `FM_S3_ACCESS` and `FM_S3_SECRET` for a disposable private S3-compatible bucket. Use `FM_CREATE_BUCKET=1` when the disposable host may provision it. Set `FM_REQUIRE_RUNTIME_MATRIX=1` for release verification to require all live runtime scenarios. Set `FM_POSTGRESQL`, `FM_MYSQL`, `FM_SQLSERVER` and `FM_MONGODB` for the full console matrix. Optionally select a disposable namespace with `FM_TABLE_PREFIX` or `FM_MONGO_DATABASE`. SQLite uses a temporary file. `FM_NUGET_SOURCE` can select an organization mirror for third-party dependencies. The verification script uses a fresh directory, local feed and fresh NuGet cache.

The console package install switches its metadata reference with `-p:FileManagerProvider=Sqlite|PostgreSql|MySql|SqlServer|MongoDb` and reuses the same upload and suffix-read scenario. The Web sample configures the optional HTTP package and verifies a native host record and reference commit. To run it interactively, configure `FM_SAMPLE_TOKEN` for its local demonstration auth scheme. The Worker registers an independent audit subscriber. Use `--verify` to execute its local audit scenario and exit.

## Release evidence

- The metadata matrix covers SQL Server, PostgreSQL, MySQL, SQLite and MongoDB on the combinations in the [relational support guide](relational-providers.md) and [MongoDB guide](mongodb-provider.md). SQLite and MongoDB drive upload integration tests. Provider transaction and restart fixtures run against live engines.
- Object storage fixtures cover MinIO RELEASE.2025-03-12T18-04-18Z and SeaweedFS 4.52 in authenticated S3 and filer modes. The AWS SDK adapter is verified against the two S3-compatible implementations. Cloud AWS acceptance requires a separately provisioned AWS account.
- Run the existing full local test matrix with `FILEMANAGER_TEST_SQLSERVER`, `FILEMANAGER_TEST_MYSQL`, `FILEMANAGER_TEST_POSTGRESQL`, `FILEMANAGER_TEST_MONGO`, `FILEMANAGER_TEST_MONGO_STANDALONE`, `FILEMANAGER_TEST_MINIO`, `FILEMANAGER_TEST_FILER`, `FILEMANAGER_TEST_S3_GATEWAY`, `FILEMANAGER_TEST_CLAMAV_PORT` and `FILEMANAGER_TEST_NATIVE=1`. See [benchmarks and operating bounds](operations.md). The [historical import fixtures](historical-import.md) run each manifest twice.
- Preview.2 retains the `FileManager` assembly and namespace surfaces and adds migration, storage routing, media, inventory, and historical import contracts. The NuGet IDs changed from the local preview.1 names. XML documentation ships with each assembly. The release-note file documents the package ID transition.

## Maintainer release checks

The upstream project declares MIT. The public NuGet family uses the `FilePorter` ID and prefix. The NuGet exact-ID feed returned no versions for the 13 planned IDs on 2 December 2026. Before publication, verify ownership and availability again and build the approved version from a clean release commit so Source Link points to published source. Review artifact hashes, manifests, symbols, and the sample matrix. Use an authorized NuGet publishing identity and a short-lived scoped credential injected by a secret store. Publish the exact reviewed artifacts to the approved feed and verify restore, owner, version, license and symbols from the public gallery. [Upstream project and license declaration](https://github.com/mehdiqor/DotNet.Storage.FileManager#license) · [NuGet package authoring guidance](https://learn.microsoft.com/en-us/nuget/create-packages/package-authoring-best-practices)