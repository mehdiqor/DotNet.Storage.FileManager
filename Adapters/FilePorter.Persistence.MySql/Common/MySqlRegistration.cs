using FilePorter.Persistence.MySql.Infrastructure;
using FilePorter.Persistence.Relational.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using MySqlConnector;

namespace FilePorter.Persistence.MySql.Common;

public static class MySqlRegistration
{
    /// <summary>The adapter owns the connections it creates.</summary>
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

    /// <summary>The host retains ownership of the supplied connection.</summary>
    public static FilePorterBuilder UseMySql(
        this FilePorterBuilder builder,
        Func<IServiceProvider, MySqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new MySqlDialect(), resolveConnection, options);
    }
}