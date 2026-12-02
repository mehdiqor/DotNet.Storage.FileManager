using System.Data;
using System.Data.Common;

namespace FileManager.Persistence.Relational;

internal sealed class RelationalConnectionSource
{
    private readonly Func<DbConnection>? _createConnection;
    private readonly Lazy<DbConnection>? _hostConnection;

    internal RelationalConnectionSource(RelationalSettings settings, Func<DbConnection> createConnection)
    {
        Settings = settings;
        _createConnection = createConnection;
    }

    internal RelationalConnectionSource(RelationalSettings settings, Lazy<DbConnection> hostConnection)
    {
        Settings = settings;
        _hostConnection = hostConnection;
    }

    internal RelationalSettings Settings { get; }

    internal bool CanEnlist => _hostConnection is not null;

    internal bool IsHostConnection(DbConnection connection) =>
        _hostConnection is not null && ReferenceEquals(_hostConnection.Value, connection);

    internal async Task<T> UseAsync<T>(
        DbTransaction? transaction,
        Func<DbConnection, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (transaction is null)
            return await UseAsync(operation, cancellationToken);

        var connection = transaction.Connection ?? throw new InvalidOperationException("The host transaction has ended.");
        return await operation(connection);
    }

    internal async Task<T> UseAsync<T>(
        Func<DbConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        if (_hostConnection is { } host)
        {
            var connection = host.Value;
            var openedHere = connection.State == ConnectionState.Closed;
            if (openedHere)
                await connection.OpenAsync(cancellationToken);

            try
            {
                return await operation(connection);
            }
            finally
            {
                if (openedHere)
                    await connection.CloseAsync();
            }
        }

        var create = _createConnection ?? throw new InvalidOperationException("No metadata connection factory.");
        await using var owned = create();
        await owned.OpenAsync(cancellationToken);
        return await operation(owned);
    }
}