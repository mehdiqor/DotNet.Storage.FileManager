namespace FilePorter.Application.Contracts;

/// <summary>A scanner may return <see cref="ScanVerdict.Clean"/>, <see cref="ScanVerdict.Infected"/>, or <see cref="ScanVerdict.Unscanned"/>.</summary>
public sealed record ScanResult(ScanVerdict Verdict, ScanReason? Reason = null);