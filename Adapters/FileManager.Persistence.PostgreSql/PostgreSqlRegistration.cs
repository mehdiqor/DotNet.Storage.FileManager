using System.Data.Common;
using FileManager.Persistence.Relational;
using Npgsql;

namespace FileManager.Persistence.PostgreSql;

/// <summary>Configures PostgreSql metadata persistence.</summary>
public static class PostgreSqlRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FileManagerBuilder UsePostgreSql(
        this FileManagerBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseOwnedRelationalConnection(new PostgreSqlDialect(),
            () => new NpgsqlConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. Enlist an active native transaction explicitly.</summary>
    public static FileManagerBuilder UsePostgreSql(
        this FileManagerBuilder builder, Func<IServiceProvider, NpgsqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new PostgreSqlDialect(), resolveConnection, options);
    }
}

internal sealed class PostgreSqlDialect : RelationalDialect
{
    public override string PayloadType => "text";
    public override bool SupportsSchemas => true;

    public override string KeyType(int length) => $"varchar({length}) COLLATE \"C\"";
    public override string CreateSchema(string name) => $"CREATE SCHEMA IF NOT EXISTS \"{name}\"";

    public override bool IsUniqueViolation(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public override bool IsRetryable(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected };
}