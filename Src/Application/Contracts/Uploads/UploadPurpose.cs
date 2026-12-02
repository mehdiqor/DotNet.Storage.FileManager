namespace FileManager.Application.Contracts.Uploads;

/// <summary>Host-configured upload bounds and verification rules.</summary>
public sealed record UploadPurpose(long MaximumBytes, IReadOnlySet<string> MediaTypes, bool ReuseVerifiedContent = false);