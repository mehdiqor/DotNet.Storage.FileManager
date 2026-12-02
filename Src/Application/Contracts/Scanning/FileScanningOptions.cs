namespace FileManager.Application.Contracts.Scanning;

public sealed record FileScanningOptions(string Policy, TimeSpan? PollInterval = null, TimeSpan? Lease = null)
{
    internal TimeSpan Interval => PollInterval ?? TimeSpan.FromSeconds(10);
    internal TimeSpan LeaseDuration => Lease ?? TimeSpan.FromMinutes(2);
}