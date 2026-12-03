namespace FilePorter.Application.Contracts;

public sealed record MediaOptimizationInput(
    Stream Content,
    string MediaType,
    long Length,
    string? AllowedOutputMediaType = null);