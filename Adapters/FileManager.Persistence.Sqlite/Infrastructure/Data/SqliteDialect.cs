using System.Data;
using System.Data.Common;
using FileManager.Persistence.Relational.Infrastructure.Data;
using Microsoft.Data.Sqlite;

namespace FileManager.Persistence.Sqlite.Infrastructure.Data;

internal sealed class SqliteDialect : RelationalDialect
{
    public override string PayloadType => "text";
    public override IsolationLevel WriteIsolation => IsolationLevel.Serializable;

    public override string KeyType(int length) => "text COLLATE BINARY";

    public override string ListTables(string? schema) =>
        "SELECT name FROM sqlite_master WHERE type = 'table'";

    public override bool IsUniqueViolation(DbException exception) =>
        exception is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 };

    public override bool IsRetryable(DbException exception) =>
        exception is SqliteException { SqliteErrorCode: 5 or 6 };
}