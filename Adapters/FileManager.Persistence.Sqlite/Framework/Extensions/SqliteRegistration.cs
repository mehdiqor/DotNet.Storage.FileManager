using FileManager.Persistence.Relational.Framework.Extensions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FileManager.Persistence.Sqlite.Infrastructure.Data;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Data.Sqlite;

namespace FileManager.Persistence.Sqlite.Framework.Extensions;

/// <summary>Configures Sqlite metadata persistence.</summary>
public static class SqliteRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FilePorterBuilder UseSqlite(
        this FilePorterBuilder builder,
        string connectionString,
        RelationalMetadataOptions? options = null)
    {
        var settings = RelationalMetadataRegistration.ParseConnectionString<SqliteConnectionStringBuilder>(connectionString);
        if (string.IsNullOrWhiteSpace(settings.DataSource) || settings.DataSource == ":memory:" || settings.Mode == SqliteOpenMode.Memory)
            throw new FilePorterConfigurationException("Use a file-backed SQLite data source or a host-owned open connection.", nameof(connectionString));
        SQLitePCL.Batteries_V2.Init();
        return builder.UseOwnedRelationalConnection(
            new SqliteDialect(),
            () => new SqliteConnection(connectionString),
            options);
    }

    /// <summary>Uses the host's scoped connection. The host retains ownership.</summary>
    public static FilePorterBuilder UseSqlite(
        this FilePorterBuilder builder,
        Func<IServiceProvider, SqliteConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolveConnection);
        SQLitePCL.Batteries_V2.Init();
        return builder.UseHostRelationalConnection(new SqliteDialect(), resolveConnection, options);
    }
}