using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace FileManager.Infrastructure.Repositories;

public sealed record UploadBatch(
    Guid Id, string Fingerprint, DateTimeOffset ExpiresAt, bool Direct,
    ImmutableArray<UploadTargetState> Targets, string? StagingStore = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Canceled = false);