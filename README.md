# FileManager

A .NET 10 SDK for file metadata and object storage. The package family separates the core contracts from storage, processing and database integrations.

- `DotNet.Storage.FileManager` provides the SDK and its portable contracts.
- `DotNet.Storage.FileManager.Storage.S3`, `DotNet.Storage.FileManager.Storage.MinIo` and `DotNet.Storage.FileManager.Storage.SeaweedFs` provide object storage.
- `DotNet.Storage.FileManager.Processing.ClamAv` provides optional [scanning and recovery](Docs/scanning.md).
- `DotNet.Storage.FileManager.Persistence.SqlServer`, `DotNet.Storage.FileManager.Persistence.MySql`, `DotNet.Storage.FileManager.Persistence.PostgreSql` and `DotNet.Storage.FileManager.Persistence.Sqlite` provide relational metadata. See [the adapter guide](Docs/relational-providers.md).
- `DotNet.Storage.FileManager.Persistence.MongoDb` provides document metadata. See [the MongoDB guide](Docs/mongodb-provider.md).
- `DotNet.Storage.FileManager.AspNetCore` provides optional HTTP bindings. See [access and references](Docs/file-access.md).
- `DotNet.Storage.FileManager.Processing.Media` provides optional native [media optimization](Docs/operations.md).

See [adoption and release verification](Docs/adoption-and-release.md), [lifecycle event delivery](Docs/events.md) and [the API baseline](Docs/public-api.md) for the compatibility and packaging details and [the specification](Docs/source.md) for the release behavior.

Run `dotnet test` locally. The ASP.NET Core sample runs with `dotnet run --project Samples/FileManager.Sample` or `docker compose up --build`. Configure its S3 connection under `FileManager:S3` and use the `/health` and `/health/storage` endpoints to check the running host.