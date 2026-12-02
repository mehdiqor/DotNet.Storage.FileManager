using System.Text.Json.Serialization;

namespace FileManager.Application.Contracts.Uploads;

public sealed record UploadContent(
    string MediaType,
    long? DeclaredLength = null,
    string? Sha256 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Title = null);