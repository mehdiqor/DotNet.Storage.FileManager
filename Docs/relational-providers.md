# Relational metadata adapters

The relational packages use their native ADO.NET drivers on .NET 10. The shared relational package is driver-free. EF Core can supply a host-owned connection and transaction through its relational API. The adapters use the host's native transaction directly.

## Verified combinations

| Package | Driver | Database from the conformance run |
| --- | --- | --- |
| `DotNet.Storage.FileManager.Persistence.SqlServer` | Microsoft.Data.SqlClient 7.1.1 | SQL Server 2022 CU25 GDR, 16.0.4260.1 |
| `DotNet.Storage.FileManager.Persistence.MySql` | MySqlConnector 2.6.2 | MySQL 8.4.13 |
| `DotNet.Storage.FileManager.Persistence.PostgreSql` | Npgsql 10.0.3 | PostgreSQL 16.8 |
| `DotNet.Storage.FileManager.Persistence.Sqlite` | Microsoft.Data.Sqlite.Core 10.0.14 and SQLitePCLRaw bundle 3.0.3 | SQLite 3.50.4, file-backed |

## Registration and migration

Install the adapter matching the selected engine and an object storage package. Each adapter accepts either a connection string or a scoped function that resolves the host's existing native connection. Keep metadata operations sequential within a scope. Owned connections are disposed by the adapter. A host-supplied connection is borrowed and stays owned by the host. For standalone operations the adapter opens and closes it if it starts closed.

```csharp
services.AddFileManager(files => files
    .UsePostgreSql(connectionString, new RelationalMetadataOptions(Schema: "files", CaptureEvents: true))
    .UseS3(configuration.GetSection("Files:Objects")));
```

Choose `UseSqlServer`, `UseMySql`, `UsePostgreSql` or `UseSqlite` by engine. Change the storage package and its registration independently. Supply a lowercase table prefix of up to 24 characters to isolate catalogs. Schema names are supported on SQL Server and PostgreSQL. MySQL selects its database in the connection string. Use a file path for SQLite when the adapter owns per-operation connections.

Resolve `IRelationalMetadataMigrator` in a deployment scope and call `await migrator.MigrateAsync(cancellationToken: ct)`. A host can expose that call under a deployment command such as `dotnet run --project YourHost -- migrate-filemanager`. Back up the database, review the [migration definitions](../Adapters/FileManager.Persistence.Relational/RelationalMetadataMigrator.cs) and quiesce catalog writers and use one migration process at a time. Grant DDL privileges to the deployment identity. Regular SDK operations only require table read and write access. For SQLite use the SQLite backup API or take the backup with the database closed.

Version 1 creates the catalog, upload uniqueness, blob location and digest records, and the replay journal. Immutable versions, references and work leases are stored in the file snapshot under the same CAS revision. Version 2 adds committed-event capture. Version 3 builds and backfills the owner-scope cursor index. Version 4 adds durable event subscriber positions. Migrations upgrade populated catalogs in place, are forward-only, and can be repeated after an interruption. Events captured during a previous successful operation are never regenerated on replay.

## Host transaction

Configure the engine with its connection resolver overload. The following example is for a host using EF Core with Npgsql.

```csharp
services.AddFileManager(files => files
    .UsePostgreSql(sp => (NpgsqlConnection)sp.GetRequiredService<HostDbContext>().Database.GetDbConnection())
    .UseS3(configuration.GetSection("Files:Objects")));

// Resolve both from the same scope. fileId and expectedRevision identify a verified file.
await using var transaction = await hostDb.Database.BeginTransactionAsync(ct);
var staged = metadataStore.Enlist(transaction.GetDbTransaction());
hostDb.Records.Add(record);
await hostDb.SaveChangesAsync(ct);

var result = await staged.ApplyAsync(new AddReference(
    fileId, operationId, expectedRevision, DateTimeOffset.UtcNow,
    new HostReference("record", record.Id.ToString(), "attachment")), ct);

if (result.Outcome is MetadataOutcome.Applied or MetadataOutcome.Replayed)
    await transaction.CommitAsync(ct);
else
    await transaction.RollbackAsync(ct);
```

Here `metadataStore` is the scoped `IRelationalMetadataStore`. The bridge requires the exact connection instance configured in DI and an active local native transaction. It uses a command savepoint and leaves the commit or rollback to the host. Run SQL Server local transactions with `XACT_ABORT OFF` so recoverable duplicate errors can roll back to the savepoint. Keep commands and readers sequential on the connection. In SQLite, the adapter uses an immediate write transaction, so contention waits up to the driver timeout and then returns a retryable failure.

On `MetadataRetryException`, roll back and retry the entire database unit of work. Use stable operation IDs and timestamps for replay when a commit acknowledgement is lost. Reuse an ID only with the identical command. Plan byte verification and cleanup outside the transaction. A cleanup lease prevents a new reference to that file and cannot be granted while references remain. Each physical location has one owning file until shared content retention is implemented. Use a canonical store identity that includes the relevant storage bucket or namespace.

## Local verification

`dotnet test` runs the file-backed SQLite fixture and in-memory adapter checks. Set the following variables to exercise the other engines, using disposable databases:

| Variable | Target |
| --- | --- |
| `FILEMANAGER_TEST_SQLSERVER` | SQL Server connection string |
| `FILEMANAGER_TEST_MYSQL` | MySQL connection string |
| `FILEMANAGER_TEST_POSTGRESQL` | PostgreSQL connection string |

Each engine runs the shared uniqueness, replay, concurrency and pagination checks and verifies fresh install, populated upgrades, rollback and committed host references. The tests preserve sub-microsecond UTC event timestamps as integer ticks. The fixtures do not measure throughput or maximum catalog size.