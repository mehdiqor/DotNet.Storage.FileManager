namespace FileManager.Infrastructure.Repositories;

/// <summary>Advertised metadata features for a configured store.</summary>
[Flags]
public enum MetadataCapabilities
{
    None = 0,
    HostTransactions = 1,
    EventCapture = 2
}