namespace FileManager.Infrastructure.Repositories;

/// <summary>Processing or recovery work coordinated through expiring leases.</summary>
public enum MetadataWorkKind { Cleanup, Verify, Scan, Optimize, RetireRepresentation }