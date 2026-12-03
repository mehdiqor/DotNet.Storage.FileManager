using System.Text.Json.Serialization;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;

namespace FileManager.Domain.Entities;

/// <summary>Logical file and its two current representations.</summary>
public sealed record CatalogFile
{
    [JsonConstructor]
    private CatalogFile() { }

    public Guid Id { get; init; }
    public long Revision { get; init; }
    public string OwnerScope { get; init; } = "";
    public string Purpose { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Title { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public FileLifecycle State { get; init; }
    public Representation? Main { get; init; }
    public Representation? Thumbnail { get; init; }
    public Guid? ActiveSession { get; init; }
    public int SessionCount { get; init; }
    public DateTimeOffset? DeleteAfter { get; init; }

    public static CatalogFile Create(Guid id, string scope, string purpose, string name, string? title, DateTimeOffset now) =>
        new() { Id = id, OwnerScope = scope, Purpose = purpose, Name = name, Title = title, CreatedAt = now };

    public Representation? GetSlot(RepresentationSlot slot) => slot switch
    {
        RepresentationSlot.Main => Main,
        RepresentationSlot.Thumbnail => Thumbnail,
        _ => throw new FileOperationException(FileError.InvalidRequest)
    };

    internal CatalogFile SetSlot(RepresentationSlot slot, Representation value) => slot switch
    {
        RepresentationSlot.Main => this with { Main = value, State = FileLifecycle.Available },
        RepresentationSlot.Thumbnail => this with { Thumbnail = value },
        _ => throw new FileOperationException(FileError.InvalidRequest)
    };

    internal CatalogFile Reserve(Guid sessionId)
    {
        if (ActiveSession is not null || SessionCount >= 8 || State is FileLifecycle.Deleting or FileLifecycle.Deleted)
            throw new FileOperationException(FileError.Conflict);

        return this with { ActiveSession = sessionId, SessionCount = SessionCount + 1 };
    }
}