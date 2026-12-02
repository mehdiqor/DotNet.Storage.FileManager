using FileManager.Persistence.Relational;
using MySqlConnector;

namespace FileManager.Persistence.MySql;

/// <summary>Configures MySql metadata persistence.</summary>
public static class MySqlRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FileManagerBuilder UseMySql(
        this FileManagerBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseOwnedRelationalConnection(new MySqlDialect(),
            () => new MySqlConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. Enlist an active native transaction explicitly.</summary>
    public static FileManagerBuilder UseMySql(
        this FileManagerBuilder builder, Func<IServiceProvider, MySqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new MySqlDialect(), resolveConnection, options);
    }
}