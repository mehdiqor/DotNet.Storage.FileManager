namespace FileManager.Uploads;

/// <summary>Host-configured upload bounds and verification rules.</summary>
public sealed record UploadPurpose(long MaximumBytes, IReadOnlySet<string> MediaTypes, bool ReuseVerifiedContent = false);

public sealed class FileUploadOptions
{
    public IDictionary<string, UploadPurpose> Purposes { get; } = new Dictionary<string, UploadPurpose>(StringComparer.Ordinal);
    public IDictionary<string, Func<ReadOnlyMemory<byte>, bool>> CustomSignatures { get; } =
        new Dictionary<string, Func<ReadOnlyMemory<byte>, bool>>(StringComparer.Ordinal);
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromMinutes(15);
    public long SpoolQuotaBytes { get; set; } = 1024L * 1024 * 1024;
    public string SpoolDirectory { get; set; } = Path.GetTempPath();
}