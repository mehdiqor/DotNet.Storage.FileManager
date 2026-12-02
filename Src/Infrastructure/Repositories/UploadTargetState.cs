using System.Text.Json.Serialization;

namespace FileManager.Infrastructure.Repositories;

public sealed record UploadTargetState(
    Guid Id, RepresentationSlot Slot, string MediaType, long? DeclaredLength,
    string? DeclaredDigest, Guid? PublishedBlobId = null, string? ObjectVersion = null, string? RejectedVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null);