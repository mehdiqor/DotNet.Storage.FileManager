namespace FileManager.Application.Contracts.Operations;

public sealed record MediaOptimizationOptions(
    IReadOnlySet<string> Purposes,
    long MaximumInputBytes = 128L * 1024 * 1024,
    double MinimumSavings = 0.1,
    int ConcurrentJobs = 2,
    TimeSpan? JobTimeout = null,
    IReadOnlyCollection<MediaConversion>? Conversions = null);