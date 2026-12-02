namespace FileManager.Application.Contracts;

/// <summary>Scanner outcome. A service may return Clean, Infected or Unscanned.</summary>
public sealed record ScanResult(ScanVerdict Verdict, ScanReason? Reason = null);