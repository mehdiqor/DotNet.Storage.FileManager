namespace FileManager.Infrastructure.Repositories;

/// <summary>
/// One atomic intent. Use a new operation ID for a changed intent and replay the identical intent
/// after an ambiguous commit. Revision zero is reserved for a new upload.
/// </summary>
public abstract record MetadataCommand(Guid FileId, Guid OperationId, long ExpectedRevision, DateTimeOffset At)
{
    /// <summary>Optional committed event. Capture depends on store configuration.</summary>
    public MetadataEvent? Event { get; init; }
}