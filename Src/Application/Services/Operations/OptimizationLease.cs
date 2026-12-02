namespace FileManager.Application.Services.Operations;

internal sealed record OptimizationLease(Guid WorkId, Guid Token, DateTimeOffset ClaimedAt);