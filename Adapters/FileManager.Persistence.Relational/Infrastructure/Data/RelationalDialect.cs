using System.Data;
using System.Data.Common;

namespace FileManager.Persistence.Relational.Infrastructure.Data;

/// <summary>Database-specific SQL and expected native errors for a relational adapter.</summary>
public abstract class RelationalDialect
{
    /// <summary>Text column type capable of storing a complete metadata snapshot.</summary>
    public abstract string PayloadType { get; }

    /// <summary>Type and collation for canonical ASCII index keys.</summary>
    public abstract string KeyType(int length);

    public virtual bool SupportsSchemas => false;
    public virtual string? DefaultSchema => null;
    public virtual IsolationLevel WriteIsolation => IsolationLevel.ReadCommitted;

    public virtual string CreateTable(string name, string columns) =>
        $"CREATE TABLE IF NOT EXISTS {name} ({columns})";

    public virtual string Qualify(string schema, string table) => $"\"{schema}\".{table}";

    public abstract string ListTables(string? schema);

    public virtual string InlineIndexes(params (string Name, string Columns)[] indexes) => "";

    public virtual string? CreateIndex(string table, string name, string columns) =>
        $"CREATE INDEX IF NOT EXISTS {name} ON {table} ({columns})";

    public virtual string Limit(string orderedQuery) => $"{orderedQuery} LIMIT @limit";

    public abstract bool IsUniqueViolation(DbException exception);
    public abstract bool IsRetryable(DbException exception);
}