using FileManager.Persistence.Relational;
using Microsoft.Data.SqlClient;

namespace FileManager.Persistence.SqlServer;

/// <summary>Configures SqlServer metadata persistence.</summary>
public static class SqlServerRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FileManagerBuilder UseSqlServer(
        this FileManagerBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseOwnedRelationalConnection(new SqlServerDialect(),
            () => new SqlConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. Enlist an active native transaction explicitly.</summary>
    public static FileManagerBuilder UseSqlServer(
        this FileManagerBuilder builder, Func<IServiceProvider, SqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new SqlServerDialect(), resolveConnection, options);
    }
}