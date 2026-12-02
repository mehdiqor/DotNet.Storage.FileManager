namespace FileManager.Infrastructure.Repositories;

/// <summary>An opaque host record and slot within the file's owner scope.</summary>
public sealed record HostReference(string Kind, string RecordId, string Slot);