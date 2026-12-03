using System.Data.Common;
using FileManager.Persistence.Relational.Infrastructure.Data;
using Microsoft.Data.SqlClient;

namespace FileManager.Persistence.SqlServer.Infrastructure.Data;

internal sealed class SqlServerDialect : RelationalDialect
{
    public override string PayloadType => "nvarchar(max)";
    public override bool SupportsSchemas => true;
    public override string DefaultSchema => "dbo";
    public override string Qualify(string schema, string table) => $"[{schema}].{table}";

    public override string KeyType(int length) => $"varchar({length}) COLLATE Latin1_General_100_BIN2";

    public override string CreateTable(string name, string columns) =>
        $"IF OBJECT_ID(N'{name}', 'U') IS NULL CREATE TABLE {name} ({columns})";

    public override string Limit(string orderedQuery) => $"{orderedQuery} OFFSET 0 ROWS FETCH NEXT @limit ROWS ONLY";

    public override string ListTables(string? schema) =>
        $"SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID({(schema is null ? "SCHEMA_NAME()" : $"N'{schema}'")})";

    public override string CreateIndex(string table, string name, string columns) =>
        $"""
        IF NOT EXISTS (
            SELECT 1
            FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'{table}') AND name = N'{name}'
        )
            CREATE INDEX {name} ON {table} ({columns})
        """;

    public override bool IsUniqueViolation(DbException exception) => exception is SqlException { Number: 2601 or 2627 };
    public override bool IsRetryable(DbException exception) => exception is SqlException { Number: 1205 or 1222 or 3960 or 2714 or 1913 };
}