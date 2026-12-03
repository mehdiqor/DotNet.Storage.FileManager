namespace FilePorter.Application.Contracts;

/// <summary>Host-configured upload bounds and verification rules.</summary>
public sealed record UploadPurpose(long MaximumBytes, IReadOnlySet<string> MediaTypes);