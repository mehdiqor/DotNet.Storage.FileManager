using System.Data;
using System.Data.Common;

namespace FileManager.Persistence.Relational;

/// <summary>Database-specific SQL and expected native errors for a relational adapter.</summary>
public abstract class RelationalDialect
{
    /// <summary>Text column type capable of storing a complete metadata snapshot.</summary>
    public abstract string PayloadType { get; }

    /// <summary>Type and collation for canonical ASCII index keys.</summary>
    public abstract string KeyType(int length);

    public virtual bool SupportsSchemas => false;
    public virtual IsolationLevel WriteIsolation => IsolationLevel.ReadCommitted;

    public virtual string CreateTable(string name, string columns) =>
        $"CREATE TABLE IF NOT EXISTS {name} ({columns})";

    public virtual string? CreateSchema(string name) => null;

    public virtual string Qualify(string schema, string table) => $"\"{schema}\".{table}";

    public virtual string CreateSavepoint(string name) => $"SAVEPOINT {name}";
    public virtual string RollbackToSavepoint(string name) => $"ROLLBACK TO SAVEPOINT {name}";
    public virtual string? ReleaseSavepoint(string name) => $"RELEASE SAVEPOINT {name}";

    public virtual string Limit(string orderedQuery) => $"{orderedQuery} LIMIT @limit";

    public abstract bool IsUniqueViolation(DbException exception);
    public abstract bool IsRetryable(DbException exception);
}