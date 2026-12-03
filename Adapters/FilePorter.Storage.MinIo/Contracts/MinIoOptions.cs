namespace FilePorter.Storage.MinIo.Contracts;

public sealed class MinIoOptions
{
    public const string SectionName = "Storage:MinIO";

    /// <summary>Accepts a URL or a host and port. <see cref="UseSsl"/> selects the scheme when it is omitted.</summary>
    public string Endpoint { get; init; } = string.Empty;

    public string AccessKey { get; init; } = string.Empty;

    public string SecretKey { get; init; } = string.Empty;

    public string BucketName { get; init; } = "files";

    public bool UseSsl { get; init; } = false;

    public string? Region { get; init; }
    public string? StoreIdentity { get; init; }
}