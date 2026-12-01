using System.Data;
using System.Data.Common;
using FileManager.Persistence.Relational;
using Microsoft.Data.Sqlite;

namespace FileManager.Persistence.Sqlite;

/// <summary>Configures Sqlite metadata persistence.</summary>
public static class SqliteRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FileManagerBuilder UseSqlite(
        this FileManagerBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        SQLitePCL.Batteries_V2.Init();
        return builder.UseOwnedRelationalConnection(new SqliteDialect(),
            () => new SqliteConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. Enlist an active native transaction explicitly.</summary>
    public static FileManagerBuilder UseSqlite(
        this FileManagerBuilder builder, Func<IServiceProvider, SqliteConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        SQLitePCL.Batteries_V2.Init();
        return builder.UseHostRelationalConnection(new SqliteDialect(), resolveConnection, options);
    }
}

internal sealed class SqliteDialect : RelationalDialect
{
    public override string PayloadType => "text";
    public override IsolationLevel WriteIsolation => IsolationLevel.Serializable;

    public override string KeyType(int length) => "text COLLATE BINARY";

    public override bool IsUniqueViolation(DbException exception) =>
        exception is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 };

    public override bool IsRetryable(DbException exception) =>
        exception is SqliteException { SqliteErrorCode: 5 or 6 };
}