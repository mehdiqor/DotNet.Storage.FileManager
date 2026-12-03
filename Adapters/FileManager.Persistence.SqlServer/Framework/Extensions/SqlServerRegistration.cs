using FileManager.Persistence.Relational.Framework.Extensions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FileManager.Persistence.SqlServer.Infrastructure.Data;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Data.SqlClient;

namespace FileManager.Persistence.SqlServer.Framework.Extensions;

/// <summary>Configures SqlServer metadata persistence.</summary>
public static class SqlServerRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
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

    /// <summary>Uses the host's scoped connection. The host retains ownership.</summary>
    public static FilePorterBuilder UseSqlServer(
        this FilePorterBuilder builder,
        Func<IServiceProvider, SqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new SqlServerDialect(), resolveConnection, options);
    }
}