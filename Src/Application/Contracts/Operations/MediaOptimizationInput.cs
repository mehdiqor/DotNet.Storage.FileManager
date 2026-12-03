namespace FilePorter.Application.Contracts.Operations;

public sealed record MediaOptimizationInput(
    Stream Content,
    string MediaType,
    long Length,
    string? AllowedOutputMediaType = null);