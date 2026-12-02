namespace FileManager.Application.Contracts.Scanning;

public sealed record ScanRecoveryReport(Guid? Cursor, int Claimed, int Resolved, int Pending, TimeSpan? OldestAge);