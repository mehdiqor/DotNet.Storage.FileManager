using System.Data.Common;
using System.Text.Json;
using FileManager.Infrastructure.Repositories;
using static FileManager.Persistence.Relational.RelationalCommands;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalMetadataQueries(
    RelationalConnectionSource source,
    DbTransaction? transaction)
{
    private readonly string _files = source.Settings.Table("files");
    private readonly string _scopes = source.Settings.Table("scopes");
    private readonly string _migrations = source.Settings.Table("migrations");
    private bool _scopeIndexAvailable;

    internal async Task<FileSnapshot?> FindAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await source.UseAsync(transaction, connection => ReadFileAsync(connection, transaction, fileId, cancellationToken),
            cancellationToken);

    internal async Task<IReadOnlyList<FileSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fileIds.Count, 1000);
        if (fileIds.Count == 0)
            return [];

        var parameters = fileIds.Distinct().Select((id, index) => (Name: $"id{index}", Value: (object)id.ToString("N")))
            .ToArray();
        var values = string.Join(", ", parameters.Select(parameter => $"@{parameter.Name}"));
        return await source.UseAsync(transaction, connection => ReadPageAsync(connection,
            $"SELECT payload FROM {_files} WHERE file_id IN ({values})", cancellationToken, parameters),
            cancellationToken);
    }

    internal async Task<FileSnapshot?> FindUploadAsync(
        string ownerScope, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var key = MetadataTransitions.UploadKey(ownerScope, idempotencyKey);
        return await source.UseAsync(transaction, connection => ReadSnapshotAsync(connection, transaction,
            $"SELECT payload FROM {_files} WHERE upload_key = @key", key, cancellationToken), cancellationToken);
    }

    internal async Task<IReadOnlyList<FileSnapshot>> ListAsync(
        Guid? after, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);

        var sql = source.Settings.Dialect.Limit(
            $"SELECT payload FROM {_files} WHERE file_id > @after ORDER BY file_id");
        return await source.UseAsync(transaction, connection => ReadPageAsync(connection, sql, cancellationToken,
            ("after", after?.ToString("N") ?? string.Empty), ("limit", limit)), cancellationToken);
    }

    internal async Task<IReadOnlyList<FileSnapshot>> ListScopeAsync(
        string ownerScope, Guid? after, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        var owner = MetadataTransitions.ScopeKey(ownerScope);

        return await source.UseAsync(transaction, async connection =>
        {
            if (!await HasScopeIndexAsync(connection, transaction, cancellationToken))
                throw new InvalidOperationException("Run the FileManager schema migration before querying owner scopes.");

            var sql = source.Settings.Dialect.Limit($"""
                SELECT files.payload FROM {_scopes} scopes
                JOIN {_files} files ON files.file_id = scopes.file_id
                WHERE scopes.owner_key = @owner AND scopes.file_id > @after ORDER BY scopes.file_id
                """);
            return await ReadPageAsync(connection, sql, cancellationToken, ("owner", owner),
                ("after", after?.ToString("N") ?? string.Empty), ("limit", limit));
        }, cancellationToken);
    }

    internal async Task<IReadOnlyList<FileSnapshot>> ListMatchingAsync(string ownerScope, MetadataLookup filter,
        Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        var key = MetadataLookupKeys.For(ownerScope, filter);
        var sql = source.Settings.Dialect.Limit($"""
            SELECT files.payload FROM {source.Settings.Table("lookups")} lookup
            JOIN {_files} files ON files.file_id = lookup.file_id
            WHERE lookup.lookup_key = @key AND lookup.file_id > @after ORDER BY lookup.file_id
            """);
        return await source.UseAsync(transaction, connection => ReadPageAsync(connection, sql, cancellationToken,
            ("key", key), ("after", after?.ToString("N") ?? string.Empty), ("limit", limit)), cancellationToken);
    }

    internal async Task<FileSnapshot?> ReadFileAsync(
        DbConnection connection, DbTransaction? activeTransaction, Guid fileId, CancellationToken cancellationToken) =>
        await ReadSnapshotAsync(connection, activeTransaction, $"SELECT payload FROM {_files} WHERE file_id = @key",
            fileId.ToString("N"), cancellationToken);

    private static async Task<FileSnapshot?> ReadSnapshotAsync(
        DbConnection connection, DbTransaction? transaction, string sql, string key, CancellationToken cancellationToken)
    {
        await using var command = Create(connection, transaction, sql, ("key", key));
        return await command.ExecuteScalarAsync(cancellationToken) is string payload ? Deserialize(payload) : null;
    }

    private async Task<IReadOnlyList<FileSnapshot>> ReadPageAsync(DbConnection connection, string sql,
        CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var command = Create(connection, transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var results = new List<FileSnapshot>();
        while (await reader.ReadAsync(ct))
            results.Add(Deserialize(reader.GetString(0)));

        return results;
    }

    private static FileSnapshot Deserialize(string payload) =>
        JsonSerializer.Deserialize<FileSnapshot>(payload) ?? throw new InvalidDataException("Invalid file metadata snapshot.");

    internal async Task<bool> HasScopeIndexAsync(DbConnection connection, DbTransaction? activeTransaction, CancellationToken ct)
    {
        if (_scopeIndexAvailable)
            return true;

        var version = await RelationalMetadataMigrator.CurrentVersionAsync(connection, _migrations, ct, activeTransaction);
        _scopeIndexAvailable = version >= RelationalMetadataMigrator.ScopeIndexVersion;
        return _scopeIndexAvailable;
    }
}