namespace FilePorter.Application.Contracts;

public sealed record UploadPurpose(long MaximumBytes, IReadOnlySet<string> MediaTypes);