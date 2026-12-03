using FilePorter.Persistence.PostgreSql.Infrastructure;
using FilePorter.Persistence.Relational.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Npgsql;

namespace FilePorter.Persistence.PostgreSql.Common;

public static class PostgreSqlRegistration
{
    /// <summary>The adapter owns the connections it creates.</summary>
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

    /// <summary>The host retains ownership of the supplied connection.</summary>
    public static FilePorterBuilder UsePostgreSql(
        this FilePorterBuilder builder,
        Func<IServiceProvider, NpgsqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new PostgreSqlDialect(), resolveConnection, options);
    }
}