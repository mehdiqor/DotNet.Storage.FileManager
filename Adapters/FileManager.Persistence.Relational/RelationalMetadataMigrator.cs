using System.Data.Common;
using System.Text.Json;
using FileManager.Infrastructure.Repositories;
using static FileManager.Persistence.Relational.RelationalCommands;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalMetadataMigrator(RelationalConnectionSource source) : IRelationalMetadataMigrator
{
    private const int LatestVersion = 6;
    internal const int LookupVersion = 6;
    internal const int ScopeIndexVersion = 3;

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

                if (version == ScopeIndexVersion)
                    await BackfillScopeAsync(connection, settings, cancellationToken);

                if (version == LookupVersion)
                    await BackfillLookupsAsync(connection, settings, cancellationToken);

                await ExecuteAsync(connection, null, cancellationToken,
                    $"INSERT INTO {migrations} (version) VALUES (@version)", ("version", version));
            }

            return current;
        }, cancellationToken);
    }

    internal static async Task<int> CurrentVersionAsync(
        DbConnection connection, string migrations, CancellationToken cancellationToken, DbTransaction? transaction = null)
    {
        await using var command = Create(connection, transaction, $"SELECT MAX(version) FROM {migrations}");
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? 0 : Convert.ToInt32(result);
    }

    private static async Task BackfillScopeAsync(DbConnection connection, RelationalSettings settings, CancellationToken ct)
    {
        var files = settings.Table("files");
        var scopes = settings.Table("scopes");
        var cursor = string.Empty;
        var query = settings.Dialect.Limit(
            $"SELECT file_id, payload FROM {files} WHERE file_id > @after ORDER BY file_id");

        while (true)
        {
            var page = new List<(string Id, string Scope)>(100);
            await using (var command = Create(connection, null, query, ("after", cursor), ("limit", 100)))
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var file = JsonSerializer.Deserialize<FileSnapshot>(reader.GetString(1))
                        ?? throw new InvalidDataException("Invalid file metadata snapshot.");
                    page.Add((reader.GetString(0), MetadataTransitions.ScopeKey(file.Upload.OwnerScope)));
                }
            }

            foreach (var (file, scope) in page)
                await WriteScopeAsync(connection, null, scopes, file, scope, ct);

            if (page.Count < 100)
                return;

            cursor = page[^1].Id;
        }
    }

    private static async Task BackfillLookupsAsync(DbConnection connection, RelationalSettings settings, CancellationToken ct)
    {
        var table = settings.Table("lookups");
        var query = settings.Dialect.Limit(
            $"SELECT payload FROM {settings.Table("files")} WHERE file_id > @after ORDER BY file_id");
        var cursor = string.Empty;
        while (true)
        {
            var page = new List<FileSnapshot>(100);
            await using (var command = Create(connection, null, query, ("after", cursor), ("limit", 100)))
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                    page.Add(JsonSerializer.Deserialize<FileSnapshot>(reader.GetString(0))
                        ?? throw new InvalidDataException("Invalid file metadata snapshot."));
            }

            foreach (var file in page)
                await WriteLookupsAsync(connection, null, table, file.Id.ToString("N"),
                    MetadataLookupKeys.For(file).ToHashSet(StringComparer.Ordinal), ct);

            if (page.Count < 100)
                return;

            cursor = page[^1].Id.ToString("N");
        }
    }

    internal static async Task WriteLookupsAsync(DbConnection connection, DbTransaction? transaction,
        string table, string id, IReadOnlySet<string> keys, CancellationToken ct, IReadOnlySet<string>? previous = null)
    {
        if (previous is null)
            await ExecuteAsync(connection, transaction, ct, $"DELETE FROM {table} WHERE file_id = @id", ("id", id));
        else
        {
            foreach (var key in previous.Except(keys))
                await ExecuteAsync(connection, transaction, ct,
                    $"DELETE FROM {table} WHERE lookup_key = @key AND file_id = @id", ("key", key), ("id", id));
        }

        foreach (var key in previous is null ? keys : keys.Except(previous))
            await ExecuteAsync(connection, transaction, ct,
                $"INSERT INTO {table} (lookup_key, file_id) VALUES (@key, @id)", ("key", key), ("id", id));
    }

    internal static async Task WriteScopeAsync(DbConnection connection, DbTransaction? transaction,
        string table, string file, string owner, CancellationToken ct)
    {
        await ExecuteAsync(connection, transaction, ct, $"DELETE FROM {table} WHERE file_id = @file", ("file", file));
        await ExecuteAsync(connection, transaction, ct, $"INSERT INTO {table} (owner_key, file_id) VALUES (@owner, @file)",
            ("owner", owner), ("file", file));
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

        if (version == ScopeIndexVersion)
        {
            yield return dialect.CreateTable(settings.Table("scopes"), $"""
                owner_key {hash} NOT NULL,
                file_id {id} NOT NULL UNIQUE,
                PRIMARY KEY (owner_key, file_id),
                FOREIGN KEY (file_id) REFERENCES {settings.Table("files")} (file_id)
                """);
        }

        if (version == 4)
        {
            yield return dialect.CreateTable(settings.Table("event_positions"), $"""
                position_id {hash} NOT NULL PRIMARY KEY,
                revision BIGINT NOT NULL,
                payload {payload} NOT NULL
                """);
        }

        if (version == 5)
        {
            yield return dialect.CreateTable(settings.Table("reference_slots"), $"""
                slot_key {hash} NOT NULL PRIMARY KEY,
                revision BIGINT NOT NULL
                """);
        }

        if (version == LookupVersion)
        {
            yield return dialect.CreateTable(settings.Table("lookups"), $"""
                lookup_key {hash} NOT NULL,
                file_id {id} NOT NULL,
                PRIMARY KEY (lookup_key, file_id),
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