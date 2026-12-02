using System.Data.Common;
using FileManager.Persistence.Relational;
using MySqlConnector;

namespace FileManager.Persistence.MySql;

internal sealed class MySqlDialect : RelationalDialect
{
    public override string PayloadType => "longtext CHARACTER SET utf8mb4";

    public override string KeyType(int length) => $"varchar({length}) CHARACTER SET ascii COLLATE ascii_bin";

    public override bool IsUniqueViolation(DbException exception) =>
        exception is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };

    public override bool IsRetryable(DbException exception) =>
        exception is MySqlException { ErrorCode: MySqlErrorCode.LockDeadlock or MySqlErrorCode.LockWaitTimeout };
}