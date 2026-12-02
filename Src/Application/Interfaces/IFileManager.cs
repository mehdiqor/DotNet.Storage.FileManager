using FileManager.Application.Interfaces.Files;
using FileManager.Application.Interfaces.Uploads;

namespace FileManager.Application.Interfaces;

/// <summary>The scoped SDK entry point. Resolve after configuring metadata, storage and host access policy.</summary>
public interface IFileManager
{
    IFileUploads Uploads { get; }
    IFileReader Files { get; }
    IFileReferences References { get; }
    IFileMaintenance Maintenance { get; }
}