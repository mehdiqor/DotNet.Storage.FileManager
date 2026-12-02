using FileManager.Application.Contracts.Import;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Import;

/// <summary>Verified references to immutable historical objects. Keep the source frozen through the host commit.</summary>
public sealed class PreparedHistoricalFile
{
    internal PreparedHistoricalFile(HistoricalFile file, BlobVersion main, BlobVersion? thumbnail, string fingerprint)
    {
        File = file;
        Main = main;
        Thumbnail = thumbnail;
        Fingerprint = fingerprint;
    }

    internal HistoricalFile File { get; }
    internal BlobVersion Main { get; }
    internal BlobVersion? Thumbnail { get; }
    internal string Fingerprint { get; }
}