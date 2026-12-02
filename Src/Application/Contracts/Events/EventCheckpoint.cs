namespace FileManager.Application.Contracts.Events;

/// <summary>Durable position and lease for a single subscriber and logical file.</summary>
public sealed record EventCheckpoint(
    long Revision,
    long Acknowledged,
    int Attempts,
    DateTimeOffset Due,
    Guid? Lease = null,
    bool Failed = false)
{
    public static EventCheckpoint Initial { get; } = new(0, 0, 0, DateTimeOffset.MinValue);
}