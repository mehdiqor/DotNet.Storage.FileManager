using FilePorter.Persistence.MySql.Infrastructure;
using FilePorter.Persistence.Relational.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using MySqlConnector;

namespace FilePorter.Persistence.MySql.Common;

/// <summary>Configures MySql metadata persistence.</summary>
public static class MySqlRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FilePorterBuilder UseMySql(
        this FilePorterBuilder builder,
        string connectionString,
        RelationalMetadataOptions? options = null)
    {
        var settings = RelationalMetadataRegistration.ParseConnectionString<MySqlConnectionStringBuilder>(connectionString);
        if (string.IsNullOrWhiteSpace(settings.Database))
            throw new FilePorterConfigurationException("Supply a MySQL database.", nameof(connectionString));
        return builder.UseOwnedRelationalConnection(
            new MySqlDialect(),
            () => new MySqlConnection(connectionString),
            options);
    }

    /// <summary>Uses the host's scoped connection. The host retains ownership.</summary>
    public static FilePorterBuilder UseMySql(
        this FilePorterBuilder builder,
        Func<IServiceProvider, MySqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new MySqlDialect(), resolveConnection, options);
    }
}