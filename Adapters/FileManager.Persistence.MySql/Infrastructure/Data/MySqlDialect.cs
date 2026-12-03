using System.Data.Common;
using FileManager.Persistence.Relational.Infrastructure.Data;
using MySqlConnector;

namespace FileManager.Persistence.MySql.Infrastructure.Data;

internal sealed class MySqlDialect : RelationalDialect
{
    public override string PayloadType => "longtext CHARACTER SET utf8mb4";

    public override string KeyType(int length) => $"varchar({length}) CHARACTER SET ascii COLLATE ascii_bin";

    public override string CreateTable(string name, string columns) =>
        base.CreateTable(name, columns) + " ENGINE=InnoDB";

    public override string ListTables(string? schema) =>
        "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE'";

    public override string InlineIndexes(params (string Name, string Columns)[] indexes) =>
        string.Concat(indexes.Select(index => $", INDEX {index.Name} ({index.Columns})"));

    public override string? CreateIndex(string table, string name, string columns) => null;

    public override bool IsUniqueViolation(DbException exception) =>
        exception is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };

    public override bool IsRetryable(DbException exception) =>
        exception is MySqlException { ErrorCode: MySqlErrorCode.LockDeadlock or MySqlErrorCode.LockWaitTimeout };
}