namespace FileManager.Application.Contracts.Files;

public sealed class FileLifecycleOptions
{
    public TimeSpan CleanupGracePeriod { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan CleanupLease { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MaximumDownloadLinkLifetime { get; set; } = TimeSpan.FromMinutes(15);
}