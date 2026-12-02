using System.Text.Json;
using System.Data.Common;
using FileManager.Application.Contracts.Events;
using FileManager.Application.Interfaces.Events;
using FileManager.Infrastructure.Repositories;
using static FileManager.Persistence.Relational.RelationalCommands;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalEventStore(RelationalConnectionSource source) : IFileEventStore
{
    private readonly string _events = source.Settings.Table("events");
    private readonly string _positions = source.Settings.Table("event_positions");

    public async Task<MetadataEvent?> NextAsync(Guid fileId, long after, CancellationToken cancellationToken) =>
        await CommittedAsync(async (connection, transaction) =>
        {
            var sql = source.Settings.Dialect.Limit(
                $"SELECT payload, revision FROM {_events} WHERE file_id = @file AND revision > @after ORDER BY revision");
            await using var query = Create(connection, transaction, sql, ("file", fileId.ToString("N")), ("after", after), ("limit", 1));
            await using var reader = await query.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return null;

            return Read<MetadataEvent>(reader.GetString(0)) with { Sequence = reader.GetInt64(1) };
        }, cancellationToken);

    public async Task<EventCheckpoint> GetAsync(Guid fileId, string subscriber, CancellationToken cancellationToken) =>
        await CommittedAsync(async (connection, transaction) =>
        {
            await using var query = Create(connection, transaction,
                $"SELECT payload FROM {_positions} WHERE position_id = @id", ("id", Position(fileId, subscriber)));
            var payload = await query.ExecuteScalarAsync(cancellationToken);
            return payload is string json ? Read<EventCheckpoint>(json) : EventCheckpoint.Initial;
        }, cancellationToken);

    public async Task<bool> CompareExchangeAsync(Guid fileId, string subscriber, EventCheckpoint expected,
        EventCheckpoint next, CancellationToken cancellationToken)
    {
        try
        {
            return await CommittedAsync(async (connection, transaction) =>
            {
                var id = Position(fileId, subscriber);
                var payload = JsonSerializer.Serialize(next);
                if (expected.Revision == 0)
                    return await ExecuteAsync(connection, transaction, cancellationToken,
                        $"INSERT INTO {_positions} (position_id, revision, payload) VALUES (@id, @revision, @payload)",
                        ("id", id), ("revision", next.Revision), ("payload", payload)) == 1;

                return await ExecuteAsync(connection, transaction, cancellationToken,
                    $"UPDATE {_positions} SET revision = @revision, payload = @payload WHERE position_id = @id AND revision = @expected",
                    ("id", id), ("revision", next.Revision), ("payload", payload), ("expected", expected.Revision)) == 1;
            }, cancellationToken);
        }
        catch (DbException exception) when (source.Settings.Dialect.IsUniqueViolation(exception))
        {
            return false;
        }
    }

    public async Task PruneAsync(Guid fileId, long through, DateTimeOffset before, CancellationToken cancellationToken) =>
        await CommittedAsync(async (connection, transaction) => await ExecuteAsync(connection, transaction, cancellationToken,
            $"DELETE FROM {_events} WHERE file_id = @file AND revision <= @revision AND occurred_at < @before",
            ("file", fileId.ToString("N")), ("revision", through), ("before", before.UtcTicks)), cancellationToken);

    private async Task<T> CommittedAsync<T>(Func<DbConnection, DbTransaction, Task<T>> action, CancellationToken ct) =>
        await source.UseAsync(async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(source.Settings.Dialect.WriteIsolation, ct);
            var result = await action(connection, transaction);
            await transaction.CommitAsync(ct);
            return result;
        }, ct);

    private static string Position(Guid fileId, string subscriber) =>
        MetadataTransitions.UploadKey(fileId.ToString("N"), subscriber);

    private static T Read<T>(string payload) => JsonSerializer.Deserialize<T>(payload)
        ?? throw new InvalidDataException("Invalid outbox payload.");
}