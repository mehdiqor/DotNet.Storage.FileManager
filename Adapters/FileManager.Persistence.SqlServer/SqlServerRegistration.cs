using System.Data.Common;
using FileManager.Persistence.Relational;
using Microsoft.Data.SqlClient;

namespace FileManager.Persistence.SqlServer;

/// <summary>Configures SqlServer metadata persistence.</summary>
public static class SqlServerRegistration
{
    /// <summary>Uses the supplied connection string. The adapter opens and disposes its own connections.</summary>
    public static FileManagerBuilder UseSqlServer(
        this FileManagerBuilder builder, string connectionString, RelationalMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseOwnedRelationalConnection(new SqlServerDialect(),
            () => new SqlConnection(connectionString), options);
    }

    /// <summary>Uses the host's scoped connection. Enlist an active native transaction explicitly.</summary>
    public static FileManagerBuilder UseSqlServer(
        this FileManagerBuilder builder, Func<IServiceProvider, SqlConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        return builder.UseHostRelationalConnection(new SqlServerDialect(), resolveConnection, options);
    }
}

internal sealed class SqlServerDialect : RelationalDialect
{
    public override string PayloadType => "nvarchar(max)";
    public override bool SupportsSchemas => true;
    public override string Qualify(string schema, string table) => $"[{schema}].{table}";

    public override string CreateSavepoint(string name) => $"SAVE TRANSACTION {name}";
    public override string RollbackToSavepoint(string name) => $"ROLLBACK TRANSACTION {name}";
    public override string? ReleaseSavepoint(string name) => null;

    public override string KeyType(int length) => $"varchar({length}) COLLATE Latin1_General_100_BIN2";

    public override string CreateTable(string name, string columns) =>
        $"IF OBJECT_ID(N'{name}', 'U') IS NULL CREATE TABLE {name} ({columns})";

    public override string CreateSchema(string name) =>
        $"IF SCHEMA_ID(N'{name}') IS NULL EXEC(N'CREATE SCHEMA [{name}]')";

    public override string Limit(string orderedQuery) => $"{orderedQuery} OFFSET 0 ROWS FETCH NEXT @limit ROWS ONLY";

    public override bool IsUniqueViolation(DbException exception) => exception is SqlException { Number: 2601 or 2627 };
    public override bool IsRetryable(DbException exception) => exception is SqlException { Number: 1205 or 1222 or 3960 };
}