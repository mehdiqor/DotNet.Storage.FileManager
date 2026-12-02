using FileManager.Domain.Exceptions;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using FileManager.Application.Services.Events;
using FileManager.Infrastructure.Repositories;
using static FileManager.Persistence.Relational.RelationalCommands;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalMetadataStore : IRelationalMetadataStore
{
    private readonly RelationalConnectionSource _source;
    private readonly DbTransaction? _transaction;
    private readonly string _files;
    private readonly string _operations;
    private readonly string _events;
    private readonly string _blobs;
    private readonly string _scopes;
    private readonly string _migrations;
    private bool _scopeIndexAvailable;
    private bool _lookupsAvailable;

    public RelationalMetadataStore(RelationalConnectionSource source) : this(source, null)
    {
    }

    private RelationalMetadataStore(RelationalConnectionSource source, DbTransaction? transaction)
    {
        _source = source;
        _transaction = transaction;
        _files = source.Settings.Table("files");
        _operations = source.Settings.Table("operations");
        _events = source.Settings.Table("events");
        _blobs = source.Settings.Table("blobs");
        _scopes = source.Settings.Table("scopes");
        _migrations = source.Settings.Table("migrations");
    }

    public bool IsEnlisted => _transaction is not null;

    public MetadataCapabilities Capabilities =>
        (_source.CanEnlist ? MetadataCapabilities.HostTransactions : MetadataCapabilities.None) |
        (_source.Settings.Options.CaptureEvents ? MetadataCapabilities.EventCapture : MetadataCapabilities.None);

    public IMetadataStore Enlist(DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        if (_transaction is not null || transaction.Connection is not { State: ConnectionState.Open } connection ||
            !_source.IsHostConnection(connection))
            throw new ArgumentException(
                "Enlist an active local transaction on the same host connection registered for FileManager.",
                nameof(transaction));

        return new RelationalMetadataStore(_source, transaction);
    }

    public async Task FenceReferenceAsync(string ownerScope, HostReference reference, CancellationToken cancellationToken)
    {
        if (_transaction?.Connection is not { } connection)
            throw new InvalidOperationException("Enlist the metadata store in the host transaction first.");

        var table = _source.Settings.Table("reference_slots");
        var key = MetadataTransitions.ReferenceKey(ownerScope, reference);
        await using var read = Create(connection, _transaction,
            $"SELECT revision FROM {table} WHERE slot_key = @key", ("key", key));
        var revision = await read.ExecuteScalarAsync(cancellationToken);
        try
        {
            if (revision is null)
            {
                await ExecuteAsync(connection, _transaction, cancellationToken,
                    $"INSERT INTO {table} (slot_key, revision) VALUES (@key, 1)", ("key", key));
                return;
            }

            var changed = await ExecuteAsync(connection, _transaction, cancellationToken,
                $"UPDATE {table} SET revision = revision + 1 WHERE slot_key = @key AND revision = @revision",
                ("key", key), ("revision", revision));
            if (changed != 1)
                throw new FileOperationException(FileError.Conflict);
        }
        catch (DbException exception) when (_source.Settings.Dialect.IsUniqueViolation(exception) ||
            _source.Settings.Dialect.IsRetryable(exception))
        {
            throw new MetadataRetryException(exception);
        }
    }

    public async Task<FileSnapshot?> FindAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        await WithConnectionAsync(connection => ReadFileAsync(connection, _transaction, fileId, cancellationToken),
            cancellationToken);

    public async Task<IReadOnlyList<FileSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> fileIds,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fileIds.Count, 1000);
        if (fileIds.Count == 0)
            return [];

        var parameters = fileIds.Distinct().Select((id, index) => (Name: $"id{index}", Value: (object)id.ToString("N")))
            .ToArray();
        var values = string.Join(", ", parameters.Select(parameter => $"@{parameter.Name}"));
        return await WithConnectionAsync(connection => ReadPageAsync(connection,
            $"SELECT payload FROM {_files} WHERE file_id IN ({values})", cancellationToken, parameters),
            cancellationToken);
    }

    public async Task<FileSnapshot?> FindUploadAsync(
        string ownerScope, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var key = MetadataTransitions.UploadKey(ownerScope, idempotencyKey);
        return await WithConnectionAsync(connection => ReadSnapshotAsync(connection, _transaction,
            $"SELECT payload FROM {_files} WHERE upload_key = @key", key, cancellationToken), cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListAsync(
        Guid? after, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);

        var sql = _source.Settings.Dialect.Limit(
            $"SELECT payload FROM {_files} WHERE file_id > @after ORDER BY file_id");
        return await WithConnectionAsync(connection => ReadPageAsync(connection, sql, cancellationToken,
            ("after", after?.ToString("N") ?? string.Empty), ("limit", limit)), cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListScopeAsync(
        string ownerScope, Guid? after, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        var owner = MetadataTransitions.ScopeKey(ownerScope);

        return await WithConnectionAsync(async connection =>
        {
            if (!await HasScopeIndexAsync(connection, _transaction, cancellationToken))
                throw new InvalidOperationException("Run the FileManager schema migration before querying owner scopes.");

            var sql = _source.Settings.Dialect.Limit($"""
                SELECT files.payload FROM {_scopes} scopes
                JOIN {_files} files ON files.file_id = scopes.file_id
                WHERE scopes.owner_key = @owner AND scopes.file_id > @after ORDER BY scopes.file_id
                """);
            return await ReadPageAsync(connection, sql, cancellationToken, ("owner", owner),
                ("after", after?.ToString("N") ?? string.Empty), ("limit", limit));
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<FileSnapshot>> ListMatchingAsync(string ownerScope, MetadataLookup filter,
        Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        var key = MetadataLookupKeys.For(ownerScope, filter);
        var sql = _source.Settings.Dialect.Limit($"""
            SELECT files.payload FROM {_source.Settings.Table("lookups")} lookup
            JOIN {_files} files ON files.file_id = lookup.file_id
            WHERE lookup.lookup_key = @key AND lookup.file_id > @after ORDER BY lookup.file_id
            """);
        return await WithConnectionAsync(connection => ReadPageAsync(connection, sql, cancellationToken,
            ("key", key), ("after", after?.ToString("N") ?? string.Empty), ("limit", limit)), cancellationToken);
    }

    public async Task<MetadataResult> ApplyAsync(MetadataCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var fingerprint = MetadataTransitions.Fingerprint(command);
        var dialect = _source.Settings.Dialect;

        try
        {
            return await WithConnectionAsync(async connection =>
            {
                if (_transaction is { } host)
                    return await ApplyWithinSavepointAsync(connection, host, command, fingerprint, cancellationToken);

                await using var transaction = await connection.BeginTransactionAsync(dialect.WriteIsolation, cancellationToken);
                var result = await ApplyCoreAsync(connection, transaction, command, fingerprint, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }, cancellationToken);
        }
        catch (DbException exception) when (dialect.IsUniqueViolation(exception))
        {
            return await WithConnectionAsync(connection =>
                ReadReplayAsync(connection, _transaction, command, fingerprint, cancellationToken),
                cancellationToken) ?? new(MetadataOutcome.Conflict, command.FileId);
        }
        catch (DbException exception) when (dialect.IsRetryable(exception))
        {
            throw new MetadataRetryException(exception);
        }
    }

    private async Task<MetadataResult> ApplyWithinSavepointAsync(
        DbConnection connection, DbTransaction transaction, MetadataCommand command,
        string fingerprint, CancellationToken cancellationToken)
    {
        var savepoint = $"fm_{Guid.NewGuid():N}"[..26];
        var dialect = _source.Settings.Dialect;
        var release = dialect.ReleaseSavepoint(savepoint);
        await ExecuteAsync(connection, transaction, cancellationToken, dialect.CreateSavepoint(savepoint));

        try
        {
            var result = await ApplyCoreAsync(connection, transaction, command, fingerprint, cancellationToken);
            if (release is not null)
                await ExecuteAsync(connection, transaction, cancellationToken, release);

            return result;
        }
        catch (DbException exception) when (dialect.IsRetryable(exception))
        {
            // Some engines roll back the entire native transaction on a deadlock.
            throw;
        }
        catch
        {
            if (transaction.Connection is not null)
            {
                await ExecuteAsync(connection, transaction, CancellationToken.None, dialect.RollbackToSavepoint(savepoint));
                if (release is not null)
                    await ExecuteAsync(connection, transaction, CancellationToken.None, release);
            }

            throw;
        }
    }

    private async Task<MetadataResult> ApplyCoreAsync(
        DbConnection connection, DbTransaction transaction, MetadataCommand command,
        string fingerprint, CancellationToken cancellationToken)
    {
        var replay = await ReadReplayAsync(connection, transaction, command, fingerprint, cancellationToken);
        if (replay is not null)
            return replay;

        var current = await ReadFileAsync(connection, transaction, command.FileId, cancellationToken);
        var (result, next) = MetadataTransitions.Apply(current, command);
        if (next is null)
        {
            return await ReadReplayAsync(connection, transaction, command, fingerprint, cancellationToken) ?? result;
        }

        var fileId = next.Id.ToString("N");
        var payload = JsonSerializer.Serialize(next);
        if (current is null)
        {
            await ExecuteAsync(connection, transaction, cancellationToken,
                $"INSERT INTO {_files} (file_id, upload_key, revision, payload) VALUES (@file, @key, @revision, @payload)",
                ("file", fileId), ("key", MetadataTransitions.UploadLookupKey(next.Upload)),
                ("revision", next.Revision), ("payload", payload));
        }
        else
        {
            var changed = await ExecuteAsync(connection, transaction, cancellationToken, $"""
                UPDATE {_files} SET revision = @revision, payload = @payload
                WHERE file_id = @file AND revision = @expected
                """, ("revision", next.Revision), ("payload", payload), ("file", fileId), ("expected", current.Revision));
            if (changed == 0)
            {
                return await ReadReplayAsync(connection, transaction, command, fingerprint, cancellationToken)
                    ?? new(MetadataOutcome.Conflict, command.FileId);
            }
        }

        if ((current is null || current.Upload.OwnerScope != next.Upload.OwnerScope) &&
            await HasScopeIndexAsync(connection, transaction, cancellationToken))
        {
            await RelationalMetadataMigrator.WriteScopeAsync(connection, transaction, _scopes, fileId,
                MetadataTransitions.ScopeKey(next.Upload.OwnerScope), cancellationToken);
        }

        _lookupsAvailable = _lookupsAvailable || await RelationalMetadataMigrator.CurrentVersionAsync(
            connection, _migrations, cancellationToken, transaction) >= RelationalMetadataMigrator.LookupVersion;
        if (_lookupsAvailable)
        {
            var previous = current is null ? [] : MetadataLookupKeys.For(current).ToHashSet(StringComparer.Ordinal);
            var keys = MetadataLookupKeys.For(next).ToHashSet(StringComparer.Ordinal);
            if (!previous.SetEquals(keys))
                await RelationalMetadataMigrator.WriteLookupsAsync(connection, transaction,
                    _source.Settings.Table("lookups"), fileId, keys, cancellationToken, previous);
        }

        var blob = MetadataTransitions.NewBlob(command);
        if (blob is { ContentAnchorId: null })
        {
            await ExecuteAsync(connection, transaction, cancellationToken, $"""
                INSERT INTO {_blobs} (location, file_id, blob_id, digest)
                VALUES (@location, @file, @blob, @digest)
                """, ("location", MetadataTransitions.BlobLocationKey(blob)), ("file", fileId),
                ("blob", blob.Id.ToString("N")), ("digest", blob.Sha256.ToUpperInvariant()));
        }

        if (_source.Settings.Options.CaptureEvents && LifecycleEvents.From(command, next) is { } message)
        {
            await ExecuteAsync(connection, transaction, cancellationToken, $"""
                INSERT INTO {_events} (event_id, file_id, revision, occurred_at, payload)
                VALUES (@event, @file, @revision, @at, @payload)
                """, ("event", message.Id.ToString("N")), ("file", fileId), ("revision", next.Revision),
                ("at", message.OccurredAt.UtcTicks), ("payload", JsonSerializer.Serialize(message)));
        }

        await ExecuteAsync(connection, transaction, cancellationToken, $"""
            INSERT INTO {_operations} (operation_id, file_id, fingerprint, revision)
            VALUES (@operation, @file, @fingerprint, @revision)
            """, ("operation", command.OperationId.ToString("N")), ("file", fileId),
            ("fingerprint", fingerprint), ("revision", next.Revision));

        return result;
    }

    private async Task<MetadataResult?> ReadReplayAsync(
        DbConnection connection, DbTransaction? transaction, MetadataCommand command,
        string fingerprint, CancellationToken cancellationToken)
    {
        await using var query = Create(connection, transaction,
            $"SELECT file_id, fingerprint, revision FROM {_operations} WHERE operation_id = @operation",
            ("operation", command.OperationId.ToString("N")));
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return string.Equals(reader.GetString(1), fingerprint, StringComparison.Ordinal)
            ? new(MetadataOutcome.Replayed, Guid.ParseExact(reader.GetString(0), "N"), reader.GetInt64(2))
            : new(MetadataOutcome.Conflict, command.FileId);
    }

    private async Task<FileSnapshot?> ReadFileAsync(
        DbConnection connection, DbTransaction? transaction, Guid fileId, CancellationToken cancellationToken) =>
        await ReadSnapshotAsync(connection, transaction, $"SELECT payload FROM {_files} WHERE file_id = @key",
            fileId.ToString("N"), cancellationToken);

    private static async Task<FileSnapshot?> ReadSnapshotAsync(
        DbConnection connection, DbTransaction? transaction, string sql, string key, CancellationToken cancellationToken)
    {
        await using var command = Create(connection, transaction, sql, ("key", key));
        return await command.ExecuteScalarAsync(cancellationToken) is string payload ? Deserialize(payload) : null;
    }

    private async Task<T> WithConnectionAsync<T>(Func<DbConnection, Task<T>> action, CancellationToken cancellationToken)
    {
        if (_transaction is null)
            return await _source.UseAsync(action, cancellationToken);

        var connection = _transaction.Connection ?? throw new InvalidOperationException("The host transaction has ended.");
        return await action(connection);
    }

    private async Task<IReadOnlyList<FileSnapshot>> ReadPageAsync(DbConnection connection, string sql,
        CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var command = Create(connection, _transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var results = new List<FileSnapshot>();
        while (await reader.ReadAsync(ct))
            results.Add(Deserialize(reader.GetString(0)));

        return results;
    }

    private async Task<bool> HasScopeIndexAsync(DbConnection connection, DbTransaction? transaction, CancellationToken ct)
    {
        if (_scopeIndexAvailable)
            return true;

        var version = await RelationalMetadataMigrator.CurrentVersionAsync(connection, _migrations, ct, transaction);
        _scopeIndexAvailable = version >= RelationalMetadataMigrator.ScopeIndexVersion;
        return _scopeIndexAvailable;
    }

    private static FileSnapshot Deserialize(string payload) =>
        JsonSerializer.Deserialize<FileSnapshot>(payload) ?? throw new InvalidDataException("Invalid file metadata snapshot.");
}