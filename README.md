# FilePorter

A .NET 10 SDK for file metadata and object storage. The package family separates the core contracts from storage, processing and database integrations.

- `FilePorter` provides the SDK and its portable contracts.
- `FilePorter.Storage.S3`, `FilePorter.Storage.MinIo` and `FilePorter.Storage.SeaweedFs` provide object storage.
- `FilePorter.Processing.ClamAv` provides optional [scanning and recovery](Docs/scanning.md).
- `FilePorter.Persistence.SqlServer`, `FilePorter.Persistence.MySql`, `FilePorter.Persistence.PostgreSql` and `FilePorter.Persistence.Sqlite` provide relational metadata. See [the adapter guide](Docs/relational-providers.md).
- `FilePorter.Persistence.MongoDb` provides document metadata. See [the MongoDB guide](Docs/mongodb-provider.md).
- `FilePorter.AspNetCore` provides optional HTTP bindings. See [access and references](Docs/file-access.md).
- `FilePorter.Processing.Media` provides optional native [media optimization](Docs/operations.md).

## Start with SQLite and S3

Install the two required adapters. Their dependencies supply the core SDK.

```sh
dotnet add package FilePorter.Persistence.Sqlite --prerelease
dotnet add package FilePorter.Storage.S3 --prerelease
```

```csharp
services.AddFileManager(files => files
    .UseSqlite("Data Source=files.db")
    .UseS3(new S3Options { BucketName = "my-private-files", Region = "us-east-1" })
    .UseAuthorization<AppFilePolicy>()
    .ConfigureUploads(options => options.Purposes.Add(
        "document", new(10_000_000, new HashSet<string> { "application/pdf" }))));
```

Implement `IFileAccessPolicy` in the host, apply the metadata migration, and provision a private bucket. The AWS SDK resolves credentials from the environment, profile or workload identity. The [console quickstart](Samples/Adoption/Console/Program.cs) shows a complete upload and download using environment variables.

See [adoption and release verification](Docs/adoption-and-release.md), [lifecycle event delivery](Docs/events.md) and [the API baseline](Docs/public-api.md) for the compatibility and packaging details and [the specification](Docs/source.md) for the release behavior.

Run `dotnet test` locally. The ASP.NET Core sample runs with `dotnet run --project Samples/FileManager.Sample` or `docker compose up --build`. Configure its S3 connection under `FileManager:S3` and use the `/health` and `/health/storage` endpoints to check the running host.