using System.Collections.Immutable;
using System.Text.Json.Serialization;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;

namespace FileManager.Domain.Entities;

public sealed record UploadTarget
{
    [JsonConstructor]
    private UploadTarget() { }

    public Guid Id { get; init; }
    public RepresentationSlot Slot { get; init; }
    public UploadContent Content { get; init; } = new("");
    public ImmutableArray<Guid> Attempts { get; init; } = [];
    public DateTimeOffset? LeaseUntil { get; init; }
    public Guid? Published { get; init; }
    public StoredObject? SourceObject { get; init; }
    public Representation? Retired { get; init; }

    public static UploadTarget Create(RepresentationSlot slot, UploadContent content) =>
        new() { Id = Guid.NewGuid(), Slot = slot, Content = content };

    internal UploadTarget Claim(Guid attempt, DateTimeOffset now, TimeSpan lease)
    {
        if (LeaseUntil > now || Attempts.Length >= 4)
            throw new FileOperationException(FileError.Conflict);

        return this with { Attempts = Attempts.Add(attempt), LeaseUntil = now + lease };
    }
}