using System.Text.Json.Serialization;
using FilePorter.Application.Contracts;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;

namespace FilePorter.Domain.Entities;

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

    public static CatalogFile Create(
        Guid id,
        string scope,
        string purpose,
        string name,
        string? title,
        DateTimeOffset now) =>
        new() { Id = id, OwnerScope = scope, Purpose = purpose, Name = name, Title = title, CreatedAt = now };

    public Representation? GetSlot(RepresentationSlot slot) => slot switch
    {
        RepresentationSlot.Main => Main,
        RepresentationSlot.Thumbnail => Thumbnail,
        _ => throw new FileOperationException(FileError.InvalidRequest)
    };

    internal Representation GetReadableSlot(RepresentationSlot slot, string store, bool signed)
    {
        var representation = GetSlot(slot);
        if (representation is null || representation.Store != store)
            throw new FileOperationException(FileError.Unavailable);

        var verdict = representation.Scan?.Verdict;
        if (verdict == ScanVerdict.Infected || signed && verdict == ScanVerdict.Unscanned)
            throw new FileOperationException(FileError.Unavailable);

        return representation;
    }

    internal CatalogFile RequestDeletion(DateTimeOffset due) => this with
    {
        State = FileLifecycle.Deleting,
        ActiveSession = null,
        DeleteAfter = due
    };

    internal CatalogFile ReleaseSession(Guid sessionId, DateTimeOffset pendingDeletion)
    {
        if (ActiveSession != sessionId)
            return this;

        return State == FileLifecycle.Pending
            ? RequestDeletion(pendingDeletion)
            : this with { ActiveSession = null };
    }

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