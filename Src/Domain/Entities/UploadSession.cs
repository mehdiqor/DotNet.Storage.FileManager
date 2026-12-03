using System.Text.Json.Serialization;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;

namespace FilePorter.Domain.Entities;

public sealed record UploadSession
{
    [JsonConstructor]
    private UploadSession() { }

    public Guid Id { get; init; }
    public Guid FileId { get; init; }
    public long Revision { get; init; }
    public string OwnerScope { get; init; } = "";
    public string ActorKey { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public string Store { get; init; } = "";
    public bool Direct { get; init; }
    public bool Canceled { get; init; }
    public bool Cleaning { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset CleanupAt { get; init; }
    public UploadTarget? Main { get; init; }
    public UploadTarget? Thumbnail { get; init; }

    [JsonIgnore]
    public bool Complete => (Main is null || Main.Published is not null) &&
        (Thumbnail is null || Thumbnail.Published is not null);

    public static UploadSession Create(
        CatalogFile file,
        string actorKey,
        string identity,
        string fingerprint,
        string store,
        bool direct,
        DateTimeOffset expiresAt,
        DateTimeOffset cleanupAt,
        UploadContent? main,
        UploadContent? thumbnail) =>
        new()
        {
            Id = Guid.NewGuid(),
            FileId = file.Id,
            OwnerScope = file.OwnerScope,
            ActorKey = actorKey,
            Identity = identity,
            Fingerprint = fingerprint,
            Store = store,
            Direct = direct,
            ExpiresAt = expiresAt,
            CleanupAt = cleanupAt,
            Main = main is null ? null : UploadTarget.Create(RepresentationSlot.Main, main),
            Thumbnail = thumbnail is null ? null : UploadTarget.Create(RepresentationSlot.Thumbnail, thumbnail)
        };

    public IEnumerable<UploadTarget> Targets()
    {
        if (Main is { } main)
            yield return main;
        if (Thumbnail is { } thumbnail)
            yield return thumbnail;
    }

    internal UploadTarget GetTarget(Guid id) =>
        Targets().SingleOrDefault(target => target.Id == id) ?? throw new FileOperationException(FileError.NotFound);

    internal UploadSession SetTarget(UploadTarget target) => target.Slot == RepresentationSlot.Main
        ? this with { Main = target }
        : this with { Thumbnail = target };

    internal void DemandActive(CatalogFile file, DateTimeOffset now)
    {
        if (Canceled || Cleaning || ExpiresAt <= now)
            throw new FileOperationException(FileError.Expired);
        if (file.ActiveSession != Id || file.State is FileLifecycle.Deleting or FileLifecycle.Deleted)
            throw new FileOperationException(FileError.Conflict);
    }
}