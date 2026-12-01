using System.Data.Common;
using static FileManager.Persistence.Relational.RelationalCommands;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalMetadataMigrator(RelationalConnectionSource source) : IRelationalMetadataMigrator
{
    private const int LatestVersion = 2;

    public async Task MigrateAsync(int? targetVersion = null, CancellationToken cancellationToken = default)
    {
        var target = targetVersion ?? LatestVersion;
        ArgumentOutOfRangeException.ThrowIfLessThan(target, 1, nameof(targetVersion));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(target, LatestVersion, nameof(targetVersion));

        await source.UseAsync(async connection =>
        {
            var settings = source.Settings;
            var dialect = settings.Dialect;
            var migrations = settings.Table("migrations");

            if (settings.Options.Schema is { } schema && dialect.CreateSchema(schema) is { } createSchema)
                await ExecuteAsync(connection, null, cancellationToken, createSchema);

            await ExecuteAsync(connection, null, cancellationToken,
                dialect.CreateTable(migrations, "version INT NOT NULL PRIMARY KEY"));
            var current = await CurrentVersionAsync(connection, migrations, cancellationToken);

            if (current > target)
                throw new InvalidOperationException($"Metadata schema version {current} is newer than target {target}.");

            for (var version = current + 1; version <= target; version++)
            {
                foreach (var sql in Statements(settings, version))
                    await ExecuteAsync(connection, null, cancellationToken, sql);

                await ExecuteAsync(connection, null, cancellationToken,
                    $"INSERT INTO {migrations} (version) VALUES (@version)", ("version", version));
            }

            return current;
        }, cancellationToken);
    }

    private static async Task<int> CurrentVersionAsync(
        DbConnection connection, string migrations, CancellationToken cancellationToken)
    {
        await using var command = Create(connection, null, $"SELECT MAX(version) FROM {migrations}");
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? 0 : Convert.ToInt32(result);
    }

    private static IEnumerable<string> Statements(RelationalSettings settings, int version)
    {
        var dialect = settings.Dialect;
        var id = dialect.KeyType(32);
        var hash = dialect.KeyType(64);
        var payload = dialect.PayloadType;

        if (version == 1)
        {
            yield return dialect.CreateTable(settings.Table("files"), $"""
                file_id {id} NOT NULL PRIMARY KEY,
                upload_key {hash} NOT NULL UNIQUE,
                revision BIGINT NOT NULL,
                payload {payload} NOT NULL
                """);
            yield return dialect.CreateTable(settings.Table("operations"), $"""
                operation_id {id} NOT NULL PRIMARY KEY,
                file_id {id} NOT NULL,
                fingerprint {hash} NOT NULL,
                revision BIGINT NOT NULL,
                FOREIGN KEY (file_id) REFERENCES {settings.Table("files")} (file_id)
                """);
            yield return dialect.CreateTable(settings.Table("blobs"), $"""
                location {hash} NOT NULL PRIMARY KEY,
                file_id {id} NOT NULL,
                blob_id {id} NOT NULL,
                digest {hash} NOT NULL,
                UNIQUE (file_id, blob_id),
                FOREIGN KEY (file_id) REFERENCES {settings.Table("files")} (file_id)
                """);
        }

        if (version == 2)
        {
            yield return dialect.CreateTable(settings.Table("events"), $"""
                event_id {id} NOT NULL PRIMARY KEY,
                file_id {id} NOT NULL,
                revision BIGINT NOT NULL,
                occurred_at BIGINT NOT NULL,
                payload {payload} NOT NULL,
                UNIQUE (file_id, revision),
                FOREIGN KEY (file_id) REFERENCES {settings.Table("files")} (file_id)
                """);
        }
    }
}