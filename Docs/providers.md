# Providers and schema

Use `AddFilePorter` to select one metadata store and one private object store. The host may pass connection strings, typed options or configured client factories. FilePorter does not bind settings files or environment variables.

Import `FilePorter.Common` for `AddFilePorter` and `InitializeFilePorterAsync`. Each adapter exposes its registration extensions in the namespace formed by its package name followed by `.Common`, such as `FilePorter.Persistence.Sqlite.Common` or `FilePorter.Storage.S3.Common`. Provider-specific options follow the same convention with `.Contracts`. Import `FilePorter.Persistence.Relational.Contracts` for the shared relational options.

| Adapter | Registration |
| --- | --- |
| FilePorter.Persistence.Sqlite | `UseSqlite(connectionString)`. Use a file-backed database, or supply an open shared connection for in-memory use. |
| FilePorter.Persistence.SqlServer | `UseSqlServer(connectionString)` |
| FilePorter.Persistence.PostgreSql | `UsePostgreSql(connectionString)` |
| FilePorter.Persistence.MySql | `UseMySql(connectionString)` |
| FilePorter.Persistence.MongoDb | `UseMongoDb(client, databaseName)`. Requires MongoDB 5+ and transactions on a replica set or sharded deployment. |
| FilePorter.Storage.S3 | `UseS3(client, bucketName)` or typed `S3Options`. |
| FilePorter.Storage.MinIo | `UseMinIo(client, bucketName)` or typed `MinIoOptions`. |
| FilePorter.Storage.SeaweedFs | `UseSeaweedFs(options)` for the private filer API. Supports server-mediated streams and ranges. For signed URLs use the S3 adapter with SeaweedFS's S3 gateway. |

Provision the bucket before accepting file operations. Restrict its policies so clients can write only through staging links. S3-compatible hosts need exact-key reads, conditional GETs, writes, version listing and version deletion for cleanup. Configure a stable storage identity if multiple endpoints can address the same bucket.

Run `InitializeFilePorterAsync` before using a new catalog and before starting scan recovery. Install on an empty prefix. The default prefix is `fm`. A named SQL schema must already exist. Initialization rejects a legacy catalog before making schema changes.

| Table or collection | Contents |
| --- | --- |
| `fm_files` | Scoped logical files, current main and thumbnail, scan retry and lease state, requested deletion deadline. |
| `fm_upload_sessions` | Actor-scoped retry identity, target state, replay result, abandoned write attempts and retirement pointers. |
| `fm_schema_migrations` | Compact schema version. |

Indexes live on these three objects. Both processing features use the same schema. Implement `IMetadataStore` and register it with `UseMetadata<T>()` to provide another catalog. The provider must implement revision-conditional writes, atomic two-record commits and indexed scoped/due queries. Implement `IObjectStorage` and use `UseStorage<T>()` for a custom object store.