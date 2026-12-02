using System.Collections.Immutable;
using FileManager.Application.Contracts;

namespace FileManager.Infrastructure.Repositories;

internal static class ScanTransitions
{
    internal static ImmutableArray<MetadataWork> AddWork(
        FileSnapshot file, BlobVersion blob, DateTimeOffset at) =>
        blob.ContentAnchorId is null && blob.Scan?.Verdict is ScanVerdict.Unscanned or ScanVerdict.Pending
            ? file.Work.Add(new MetadataWork(blob.Id, MetadataWorkKind.Scan, at.AddSeconds(5)))
            : file.Work;

    internal static FileSnapshot? RenewScan(FileSnapshot file, RenewScanLease command)
    {
        var work = ActiveScanLease(file, command.BlobId, command.LeaseId, command.At);
        if (work is null || command.Until <= work.LeaseUntil)
            return null;

        return file with { Work = file.Work.Replace(work, work with { LeaseUntil = command.Until }) };
    }

    internal static FileSnapshot? CompleteScan(FileSnapshot file, RecordScan command)
    {
        var work = ActiveScanLease(file, command.BlobId, command.LeaseId, command.At);
        var version = file.Versions.FirstOrDefault(blob => blob.Id == command.BlobId);
        if (work is null || version?.Scan is not { } prior || prior.Policy != command.Scan.Policy ||
            prior.Verdict is not (ScanVerdict.Unscanned or ScanVerdict.Pending))
            return null;

        var pending = command.Scan.Verdict == ScanVerdict.Unscanned;
        return file with
        {
            Versions = file.Versions.Replace(version, version with { Scan = command.Scan }),
            Work = pending
                ? file.Work.Replace(work, work with
                {
                    LeaseId = null,
                    LeaseUntil = null,
                    NotBefore = command.RetryAt,
                    Attempts = work.Attempts + 1
                })
                : file.Work.Remove(work)
        };
    }

    internal static FileSnapshot? Quarantine(FileSnapshot file, QuarantineVerifiedBlob command)
    {
        if (file.State is not (FileLifecycle.Pending or FileLifecycle.Available))
            return null;

        var version = file.Versions.FirstOrDefault(blob => blob.Id == command.BlobId && blob.ContentAnchorId is null);
        if (version is null || !string.Equals(version.Sha256, command.Sha256, StringComparison.OrdinalIgnoreCase) ||
            version.Scan?.Verdict == ScanVerdict.Infected ||
            (version.Scan is { } prior && prior.Policy != command.Scan.Policy))
            return null;

        return file with
        {
            Versions = file.Versions.Replace(version, version with { Scan = command.Scan }),
            Work = file.Work.RemoveAll(work => work.Kind == MetadataWorkKind.Scan && work.Id == version.Id)
        };
    }

    private static MetadataWork? ActiveScanLease(FileSnapshot file, Guid blobId, Guid lease, DateTimeOffset at) =>
        file.State is FileLifecycle.Available or FileLifecycle.Pending
            ? file.Work.FirstOrDefault(work => work.Kind == MetadataWorkKind.Scan && work.Id == blobId &&
                work.LeaseId == lease && work.LeaseUntil > at)
            : null;
}