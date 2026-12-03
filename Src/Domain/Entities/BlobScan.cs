using FilePorter.Application.Contracts;

namespace FilePorter.Domain.Entities;

/// <summary>Scan outcome for exact immutable bytes and their policy.</summary>
public sealed record BlobScan(string Policy, ScanVerdict Verdict, ScanReason? Reason, DateTimeOffset CheckedAt);