namespace FilePorter.Storage.SeaweedFs.Contracts;

public sealed class SeaweedFsOptions
{
    public string FilerUrl { get; init; } = string.Empty;
    public string BucketName { get; init; } = "files";
    public string? StoreIdentity { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
}