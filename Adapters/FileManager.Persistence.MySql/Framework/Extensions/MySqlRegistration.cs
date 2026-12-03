using FileManager.Persistence.MySql.Infrastructure.Data;
using FileManager.Persistence.Relational.Framework.Extensions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FilePorter.Framework.Extensions;
using MySqlConnector;

namespace FileManager.Persistence.MySql.Framework.Extensions;

/// <summary>Configures MySql metadata persistence.</summary>
public static class MySqlRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FilePorterBuilder UseMySql(
        this FilePorterBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var settings = new MySqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(settings.Database))
            throw new ArgumentException("Supply a MySQL database.", nameof(connectionString));
        return builder.UseOwnedRelationalConnection(new MySqlDialect(),
            () => new MySqlConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. The host retains ownership.</summary>
    public static FilePorterBuilder UseMySql(
        this FilePorterBuilder builder, Func<IServiceProvider, MySqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new MySqlDialect(), resolveConnection, options);
    }
}