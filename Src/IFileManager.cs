using FileManager.Files;
using FileManager.Uploads;

namespace FileManager;

/// <summary>The scoped SDK entry point. Resolve after configuring metadata, storage and host access policy.</summary>
public interface IFileManager
{
    IFileUploads Uploads { get; }
    IFileReader Files { get; }
    IFileReferences References { get; }
    IFileMaintenance Maintenance { get; }
}

internal sealed record FileManagerFacade(
    IFileUploads Uploads, IFileReader Files, IFileReferences References, IFileMaintenance Maintenance) : IFileManager;