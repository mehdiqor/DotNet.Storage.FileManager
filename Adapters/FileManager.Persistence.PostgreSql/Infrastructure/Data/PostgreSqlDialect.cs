using System.Data.Common;
using FileManager.Persistence.Relational.Infrastructure.Data;
using Npgsql;

namespace FileManager.Persistence.PostgreSql.Infrastructure.Data;

internal sealed class PostgreSqlDialect : RelationalDialect
{
    public override string PayloadType => "text";
    public override bool SupportsSchemas => true;
    public override string DefaultSchema => "public";

    public override string KeyType(int length) => $"varchar({length}) COLLATE \"C\"";
    public override string ListTables(string? schema) =>
        $"SELECT tablename FROM pg_catalog.pg_tables WHERE schemaname = {(schema is null ? "current_schema()" : $"'{schema}'")}";

    public override bool IsUniqueViolation(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public override bool IsRetryable(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected };
}