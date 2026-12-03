using System.Data.Common;
using static FileManager.Persistence.Relational.Infrastructure.Data.RelationalCommands;

namespace FileManager.Persistence.Relational.Infrastructure.Migrations;

internal sealed class RelationalCatalog(Data.RelationalSettings settings)
{
    internal async Task InitializeAsync(DbConnection connection, CancellationToken ct)
    {
        var prefix = settings.Options.TablePrefix;
        var dialect = settings.Dialect;
        var history = settings.Table("schema_migrations");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = Create(connection, null, dialect.ListTables(settings.Options.Schema)))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                names.Add(reader.GetString(0));
        }

        string[] legacy = ["migrations", "blobs", "operations", "scopes", "lookups", "reference_slots", "events", "event_positions"];
        if (legacy.Any(name => names.Contains($"{prefix}_{name}")) ||
            (names.Contains($"{prefix}_files") || names.Contains($"{prefix}_upload_sessions")) &&
            !names.Contains($"{prefix}_schema_migrations"))
            throw new InvalidOperationException("The selected prefix contains a legacy or unrecognized FilePorter catalog.");

        var id = dialect.KeyType(32);
        var hash = dialect.KeyType(64);
        var files = settings.Table("files");
        var sessions = settings.Table("upload_sessions");
        (string Name, string Columns)[] fileIndexes =
        [
            ($"{prefix}_file_scope", "owner_key, state, id"),
            ($"{prefix}_file_scan", "state, scan_due, id"),
            ($"{prefix}_file_deletion", "owner_key, delete_due, id")
        ];
        (string Name, string Columns)[] sessionIndexes = [($"{prefix}_session_cleanup", "owner_key, cleanup_due, id")];

        await ExecuteAsync(connection, null, ct, dialect.CreateTable(history, "version INT NOT NULL PRIMARY KEY"));
        await using (var command = Create(connection, null, $"SELECT MAX(version) FROM {history}"))
        {
            var version = await command.ExecuteScalarAsync(ct);
            if (version is not DBNull and not null && Convert.ToInt32(version) != 1)
                throw new InvalidOperationException("The FilePorter catalog version is unsupported.");
        }

        await ExecuteAsync(connection, null, ct, dialect.CreateTable(files, $"""
            id {id} NOT NULL PRIMARY KEY,
            revision BIGINT NOT NULL,
            owner_key {hash} NOT NULL,
            state INT NOT NULL,
            scan_due BIGINT NULL,
            delete_due BIGINT NULL,
            payload {dialect.PayloadType} NOT NULL
            """ + dialect.InlineIndexes(fileIndexes)));
        await ExecuteAsync(connection, null, ct, dialect.CreateTable(sessions, $"""
            id {id} NOT NULL PRIMARY KEY,
            revision BIGINT NOT NULL,
            owner_key {hash} NOT NULL,
            identity_key {hash} NOT NULL UNIQUE,
            cleanup_due BIGINT NOT NULL,
            payload {dialect.PayloadType} NOT NULL
            """ + dialect.InlineIndexes(sessionIndexes)));

        foreach (var (table, indexes) in new[] { (files, fileIndexes), (sessions, sessionIndexes) })
        {
            foreach (var (name, columns) in indexes)
            {
                if (dialect.CreateIndex(table, name, columns) is { } sql)
                    await ExecuteAsync(connection, null, ct, sql);
            }
        }

        try
        {
            await ExecuteAsync(connection, null, ct, $"INSERT INTO {history} (version) VALUES (1)");
        }
        catch (DbException exception) when (dialect.IsUniqueViolation(exception))
        {
            // Another initializer already recorded the same version.
        }
    }
}