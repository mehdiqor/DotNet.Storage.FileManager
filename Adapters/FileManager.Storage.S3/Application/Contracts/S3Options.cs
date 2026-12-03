namespace FileManager.Storage.S3.Application.Contracts;

public sealed class S3Options
{
    public string ServiceUrl { get; init; } = string.Empty;
    public string AccessKey { get; init; } = string.Empty;
    public string SecretKey { get; init; } = string.Empty;
    public string BucketName { get; init; } = "files";
    public string Region { get; init; } = "us-east-1";
    public bool ForcePathStyle { get; init; }
    public string? StoreIdentity { get; init; }
}