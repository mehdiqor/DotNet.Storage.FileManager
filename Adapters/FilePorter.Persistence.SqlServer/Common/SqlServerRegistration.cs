using FilePorter.Persistence.Relational.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Persistence.SqlServer.Infrastructure;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Data.SqlClient;

namespace FilePorter.Persistence.SqlServer.Common;

public static class SqlServerRegistration
{
    /// <summary>The adapter owns the connections it creates.</summary>
    public static FilePorterBuilder UseSqlServer(
        this FilePorterBuilder builder,
        string connectionString,
        RelationalMetadataOptions? options = null)
    {
        var settings = RelationalMetadataRegistration.ParseConnectionString<SqlConnectionStringBuilder>(connectionString);
        if (string.IsNullOrWhiteSpace(settings.DataSource))
            throw new FilePorterConfigurationException("Supply a SQL Server data source.", nameof(connectionString));
        return builder.UseOwnedRelationalConnection(
            new SqlServerDialect(),
            () => new SqlConnection(connectionString),
            options);
    }

    /// <summary>The host retains ownership of the supplied connection.</summary>
    public static FilePorterBuilder UseSqlServer(
        this FilePorterBuilder builder,
        Func<IServiceProvider, SqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new SqlServerDialect(), resolveConnection, options);
    }
}