namespace FileManager.Application.DTOs;

public enum ScanVerdict { Disabled, Pending, Unscanned, Clean, Infected }

public enum ScanReason { ScannerUnavailable, InputLimit, ObjectUnavailable, PolicyUnavailable }

/// <summary>Scanner outcome. A service may return Clean, Infected or Unscanned.</summary>
public sealed record ScanResult(ScanVerdict Verdict, ScanReason? Reason = null);