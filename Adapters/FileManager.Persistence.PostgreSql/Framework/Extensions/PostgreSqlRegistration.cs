using FileManager.Persistence.PostgreSql.Infrastructure.Data;
using FileManager.Persistence.Relational.Framework.Extensions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Npgsql;

namespace FileManager.Persistence.PostgreSql.Framework.Extensions;

/// <summary>Configures PostgreSql metadata persistence.</summary>
public static class PostgreSqlRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FilePorterBuilder UsePostgreSql(
        this FilePorterBuilder builder,
        string connectionString,
        RelationalMetadataOptions? options = null)
    {
        var settings = RelationalMetadataRegistration.ParseConnectionString<NpgsqlConnectionStringBuilder>(connectionString);
        if (string.IsNullOrWhiteSpace(settings.Host))
            throw new FilePorterConfigurationException("Supply a PostgreSQL host.", nameof(connectionString));
        return builder.UseOwnedRelationalConnection(
            new PostgreSqlDialect(),
            () => new NpgsqlConnection(connectionString),
            options);
    }

    /// <summary>Uses the host's scoped connection. The host retains ownership.</summary>
    public static FilePorterBuilder UsePostgreSql(
        this FilePorterBuilder builder,
        Func<IServiceProvider, NpgsqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new PostgreSqlDialect(), resolveConnection, options);
    }
}