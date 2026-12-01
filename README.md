# FileManager

A .NET 10 SDK for file metadata and object storage. The package family separates the core contracts from storage, processing and database integrations.

- `FileManager` provides the SDK and its portable contracts.
- `FileManager.Storage.S3`, `FileManager.Storage.MinIo` and `FileManager.Storage.SeaweedFs` provide object storage.
- `FileManager.Processing.ClamAv` provides optional [scanning and recovery](Docs/scanning.md).
- `FileManager.Persistence.SqlServer`, `FileManager.Persistence.MySql`, `FileManager.Persistence.PostgreSql` and `FileManager.Persistence.Sqlite` provide relational metadata. See [the adapter guide](Docs/relational-providers.md).
- `FileManager.Persistence.MongoDb` provides document metadata. See [the MongoDB guide](Docs/mongodb-provider.md).
- `FileManager.AspNetCore` provides optional HTTP bindings. See [access and references](Docs/file-access.md).
- `FileManager.Processing.Media` provides optional native [media optimization](Docs/operations.md).

See [lifecycle event delivery](Docs/events.md) and [the API baseline](Docs/public-api.md) for the compatibility and packaging details and [the specification](Docs/source.md) for the release behavior.

Run `dotnet test` locally. The ASP.NET Core sample runs with `dotnet run --project Samples/FileManager.Sample` or `docker compose up --build`. Configure its S3 connection under `FileManager:S3` and use the `/health` and `/health/storage` endpoints to check the running host.