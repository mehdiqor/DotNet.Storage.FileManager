using FilePorter.Application.Contracts;

namespace FilePorter.Domain.Entities;

public sealed record BlobScan(string Policy, ScanVerdict Verdict, ScanReason? Reason, DateTimeOffset CheckedAt);