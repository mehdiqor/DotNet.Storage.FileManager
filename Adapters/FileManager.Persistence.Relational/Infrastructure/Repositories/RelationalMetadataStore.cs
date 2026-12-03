using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FileManager.Persistence.Relational.Infrastructure.Migrations;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Enums;
using static FileManager.Persistence.Relational.Infrastructure.Data.RelationalCommands;
using FilePorter.Domain.Exceptions;

namespace FileManager.Persistence.Relational.Infrastructure.Repositories;

internal sealed class RelationalMetadataStore(
    Data.RelationalSettings settings,
    Func<DbConnection> connectionFactory,
    bool ownsConnection) : IMetadataStore
{
    private string Files => settings.Table("files");
    private string Sessions => settings.Table("upload_sessions");

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await UseAsync(async connection =>
                {
                    await new RelationalCatalog(settings).InitializeAsync(connection, cancellationToken);
                    return true;
                }, cancellationToken);
                return;
            }
            catch (DbException exception) when (attempt < 5 &&
                (settings.Dialect.IsRetryable(exception) || settings.Dialect.IsUniqueViolation(exception)))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), cancellationToken);
            }
        }
    }

    public async Task<CatalogFile?> FindFileAsync(Guid id, CancellationToken cancellationToken) =>
        (await ReadAsync<CatalogFile>(
            $"SELECT payload FROM {Files} WHERE id = @id",
            cancellationToken,
            ("id", Key(id)))).SingleOrDefault();

    public async Task<UploadSession?> FindSessionAsync(Guid id, CancellationToken cancellationToken) =>
        (await ReadAsync<UploadSession>(
            $"SELECT payload FROM {Sessions} WHERE id = @id",
            cancellationToken,
            ("id", Key(id)))).SingleOrDefault();

    public async Task<UploadSession?> FindUploadAsync(string identity, CancellationToken cancellationToken) =>
        (await ReadAsync<UploadSession>(
            $"SELECT payload FROM {Sessions} WHERE identity_key = @identity",
            cancellationToken,
            ("identity", identity))).SingleOrDefault();

    public async Task<IReadOnlyList<CatalogFile>> ListAsync(
        string scope,
        Guid? after,
        int limit,
        CancellationToken cancellationToken) =>
        await ReadAsync<CatalogFile>(settings.Dialect.Limit(
            $"SELECT payload FROM {Files} WHERE owner_key = @owner AND state = @state AND id > @after ORDER BY id"),
            cancellationToken, ("owner", Scope(scope)), ("state", (int)FileLifecycle.Available),
            ("after", after is { } id ? Key(id) : ""), ("limit", limit));

    public async Task<IReadOnlyList<CatalogFile>> DueScansAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await ReadAsync<CatalogFile>(settings.Dialect.Limit(
            $"SELECT payload FROM {Files} WHERE state = @state AND scan_due <= @now ORDER BY scan_due, id"),
            cancellationToken, ("state", (int)FileLifecycle.Available), ("now", now.UtcTicks), ("limit", limit));

    public async Task<IReadOnlyList<CatalogFile>> DueDeletionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await ReadAsync<CatalogFile>(settings.Dialect.Limit(
            $"SELECT payload FROM {Files} WHERE owner_key = @owner AND delete_due <= @now ORDER BY delete_due, id"),
            cancellationToken, ("owner", Scope(scope)), ("now", now.UtcTicks), ("limit", limit));

    public async Task<IReadOnlyList<UploadSession>> DueSessionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken) =>
        await ReadAsync<UploadSession>(settings.Dialect.Limit(
            $"SELECT payload FROM {Sessions} WHERE owner_key = @owner AND cleanup_due <= @now ORDER BY cleanup_due, id"),
            cancellationToken, ("owner", Scope(scope)), ("now", now.UtcTicks), ("limit", limit));

    public async Task<bool> CommitAsync(
        CatalogFile? originalFile,
        CatalogFile? file,
        UploadSession? originalSession,
        UploadSession? session,
        CancellationToken cancellationToken)
    {
        try
        {
            return await UseAsync(async connection =>
            {
                await using var tx = await connection.BeginTransactionAsync(settings.Dialect.WriteIsolation, cancellationToken);

                if (!await WriteFileAsync(connection, tx, originalFile, file, cancellationToken) ||
                    !await WriteSessionAsync(connection, tx, originalSession, session, cancellationToken))
                {
                    await tx.RollbackAsync(cancellationToken);
                    return false;
                }

                await tx.CommitAsync(cancellationToken);
                return true;
            }, cancellationToken);
        }
        catch (DbException exception) when (settings.Dialect.IsUniqueViolation(exception) || settings.Dialect.IsRetryable(exception))
        {
            return false;
        }
    }

    private async Task<bool> WriteFileAsync(
        DbConnection connection,
        DbTransaction tx,
        CatalogFile? original,
        CatalogFile? next,
        CancellationToken ct)
    {
        if (next is null)
            return original is null || await DeleteAsync(connection, tx, Files, original.Id, original.Revision, ct);

        var snapshot = next with { Revision = original is null ? 0 : checked(original.Revision + 1) };
        var scanDue = Min(next.Main?.ScanDue, next.Thumbnail?.ScanDue);
        var sql = original is null
            ? $"""
              INSERT INTO {Files} (id, revision, owner_key, state, scan_due, delete_due, payload)
              VALUES (@id, @rev, @owner, @state, @scan, @delete, @payload)
              """
            : $"""
              UPDATE {Files}
              SET revision = @rev, state = @state, scan_due = @scan, delete_due = @delete, payload = @payload
              WHERE id = @id AND revision = @expected
              """;

        return await ExecuteAsync(
            connection,
            tx,
            ct,
            sql,
            ("id", Key(next.Id)),
            ("rev", snapshot.Revision),
            ("owner", Scope(next.OwnerScope)),
            ("state", (int)next.State),
            ("scan", Ticks(scanDue)),
            ("delete", Ticks(next.DeleteAfter)),
            ("payload", JsonSerializer.Serialize(snapshot)),
            ("expected", original?.Revision ?? 0)) == 1;
    }

    private async Task<bool> WriteSessionAsync(
        DbConnection connection,
        DbTransaction tx,
        UploadSession? original,
        UploadSession? next,
        CancellationToken ct)
    {
        if (next is null)
            return original is null || await DeleteAsync(
                connection,
                tx,
                Sessions,
                original.Id,
                original.Revision,
                ct);

        var snapshot = next with { Revision = original is null ? 0 : checked(original.Revision + 1) };
        var sql = original is null
            ? $"""
              INSERT INTO {Sessions} (id, revision, owner_key, identity_key, cleanup_due, payload)
              VALUES (@id, @rev, @owner, @identity, @due, @payload)
              """
            : $"""
              UPDATE {Sessions}
              SET revision = @rev, cleanup_due = @due, payload = @payload
              WHERE id = @id AND revision = @expected
              """;

        return await ExecuteAsync(
            connection,
            tx,
            ct,
            sql,
            ("id", Key(next.Id)),
            ("rev", snapshot.Revision),
            ("owner", Scope(next.OwnerScope)),
            ("identity", next.Identity),
            ("due", next.CleanupAt.UtcTicks),
            ("payload", JsonSerializer.Serialize(snapshot)),
            ("expected", original?.Revision ?? 0)) == 1;
    }

    private static async Task<bool> DeleteAsync(
        DbConnection connection,
        DbTransaction tx,
        string table,
        Guid id,
        long revision,
        CancellationToken ct) =>
        await ExecuteAsync(
            connection,
            tx,
            ct,
            $"DELETE FROM {table} WHERE id = @id AND revision = @rev",
            ("id", Key(id)),
            ("rev", revision)) == 1;

    private async Task<IReadOnlyList<T>> ReadAsync<T>(
        string sql,
        CancellationToken ct,
        params (string Name, object Value)[] parameters) =>
        await UseAsync<IReadOnlyList<T>>(async connection =>
        {
            await using var command = Create(connection, null, sql, parameters);
            await using var reader = await command.ExecuteReaderAsync(ct);
            var results = new List<T>();
            while (await reader.ReadAsync(ct))
            {
                try
                {
                    var row = JsonSerializer.Deserialize<T>(reader.GetString(0))
                        ?? throw new FilePorterCatalogException(FileError.InvalidCatalogData);
                    results.Add(row);
                }
                catch (JsonException exception)
                {
                    throw new FilePorterCatalogException(FileError.InvalidCatalogData, exception);
                }
            }

            return results;
        }, ct);

    private async Task<T> UseAsync<T>(Func<DbConnection, Task<T>> operation, CancellationToken ct)
    {
        var connection = connectionFactory()
            ?? throw new FilePorterConfigurationException("The metadata factory returned no connection.");
        var openHere = connection.State != ConnectionState.Open;
        try
        {
            if (openHere)
                await connection.OpenAsync(ct);

            return await operation(connection);
        }
        finally
        {
            if (ownsConnection)
                await connection.DisposeAsync();
            else if (openHere && connection.State != ConnectionState.Closed)
                await connection.CloseAsync();
        }
    }

    private static object Ticks(DateTimeOffset? value) => value is { } timestamp ? timestamp.UtcTicks : DBNull.Value;
    private static DateTimeOffset? Min(DateTimeOffset? first, DateTimeOffset? second) =>
        first is null || second < first ? second : first;

    private static string Key(Guid id) => id.ToString("N");
    private static string Scope(string owner) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)));
}