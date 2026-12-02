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