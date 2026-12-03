using FilePorter.Persistence.Relational.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Persistence.Sqlite.Infrastructure;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Data.Sqlite;

namespace FilePorter.Persistence.Sqlite.Common;

public static class SqliteRegistration
{
    /// <summary>The adapter owns the connections it creates.</summary>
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

    /// <summary>The host retains ownership of the supplied connection.</summary>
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