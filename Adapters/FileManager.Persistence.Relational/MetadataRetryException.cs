namespace FileManager.Persistence.Relational;

/// <summary>The whole database unit of work may be retried after contention or serialization failure.</summary>
public sealed class MetadataRetryException : Exception
{
    internal MetadataRetryException(Exception innerException)
        : base("The metadata transaction encountered contention. Retry the complete database unit of work.",
            innerException)
    {
    }
}